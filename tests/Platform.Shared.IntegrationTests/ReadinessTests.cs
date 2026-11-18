using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using FluentAssertions;
using MassTransit;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NUnit.Framework;
using Platform.Shared.Caching;
using Platform.Shared.Infrastructure;
using Platform.Shared.Infrastructure.Persistence;
using Platform.Shared.Kernel.Abstractions;
using Platform.Shared.Messaging;
using Platform.Shared.Testing;
using Platform.Shared.Web;
using Testcontainers.PostgreSql;
using Testcontainers.RabbitMq;
using Testcontainers.Redis;

namespace Platform.Shared.IntegrationTests;

/// <summary>
/// Readiness against real dependencies that really fail: a service wired the platform way (database, Redis,
/// a bus with the outbox) is ready while they answer; a stopped hard dependency (connection refused) or a paused
/// one (it hangs) makes <c>/ready</c> a 503 naming the failed check — a hang within the per-check timeout, not
/// after the client gives up; once it is back, the service is ready again. Meanwhile a request that needs the
/// stopped dependency is answered 503 with <c>Retry-After</c> (not 500), and a cached read is served from its
/// source. The broker is a soft dependency: while it is down the bus is reported degraded, an event published
/// meanwhile waits in the outbox (reported degraded once it is older than its limit) and the service stays
/// ready; once the broker is back the event leaves. Liveness (<c>/health</c>) stays 200 throughout, so an
/// orchestrator never restarts a healthy process for a dependency outage. The dependencies here are this
/// fixture's own, on fixed host ports, so stopping and restarting them keeps their address and disturbs no
/// other test.
/// </summary>
[TestFixture]
public sealed class ReadinessTests
{
    private static readonly TimeSpan Recovery = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan OutboxMaxAge = TimeSpan.FromSeconds(2);
    private const string FromTheSource = "from the source";

    private PostgreSqlContainer _postgres = null!;
    private RedisContainer _redis = null!;
    private RabbitMqContainer _rabbitMq = null!;
    private WebApplication _app = null!;
    private HttpClient _client = null!;
    private string _busCheck = null!;

    [OneTimeSetUp]
    public async Task OneTimeSetUp()
    {
        _postgres = TestPostgres.Builder().WithPortBinding(FreePort(), 5432).Build();
        _redis = new RedisBuilder(TestImages.Redis).WithPortBinding(FreePort(), 6379).Build();
        _rabbitMq = new RabbitMqBuilder(TestImages.RabbitMq).WithPortBinding(FreePort(), 5672).Build();
        await Task.WhenAll(_postgres.StartAsync(), _redis.StartAsync(), _rabbitMq.StartAsync());
        await using (var db = TestDb.Create(_postgres.GetConnectionString()))
        {
            await db.Database.EnsureCreatedAsync();
        }

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Host.UseDefaultServiceProvider(options => options.ValidateOnBuild = options.ValidateScopes = true);
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Default"] = _postgres.GetConnectionString(),
            ["ConnectionStrings:redis"] = _redis.GetConnectionString(),
            [$"{OutboxReadinessOptions.SectionName}:MaxAge"] = OutboxMaxAge.ToString()
        });

        // The outages are provoked, so the failing checks, the bus reconnects, the database errors, the requests
        // failing on them and the bypassed cache are noise.
        builder.Logging.AddPlatformTestLogging(
            "Microsoft.Extensions.Diagnostics.HealthChecks", "MassTransit", "Microsoft.EntityFrameworkCore", "Npgsql",
            typeof(GlobalExceptionHandler).FullName!, typeof(RedisPlatformCache).FullName!);
        builder.Services.AddPlatformJson();
        builder.Services.AddPlatformWeb();
        builder.Services.AddPlatformInfrastructure();
        builder.Services.AddScoped<ICurrentUserProvider>(_ => new StubCurrentUser(null));
        builder.Services.AddPlatformDbContext<TestDbContext>(builder.Configuration);
        builder.Services.AddPlatformRedis(builder.Configuration);
        builder.Configuration["RabbitMQ:Host"] = _rabbitMq.GetConnectionString();
        builder.Services.AddPlatformMassTransit<TestDbContext>(builder.Configuration, bus => bus.AddConsumer<IdleConsumer>());

        _app = builder.Build();
        _app.UsePlatformWeb();

        // What a request meets while a dependency is down: the database, the session store (Redis, required), the
        // read-through cache (Redis, bypassed).
        _app.MapGet("/probe/database", async (TestDbContext db, CancellationToken ct) => await db.EventfulAggregates.CountAsync(ct));
        _app.MapGet("/probe/session", async (IDistributedCache sessions, CancellationToken ct) =>
            await sessions.GetStringAsync("probe-session", ct) ?? "no session");
        _app.MapGet("/probe/cache", async (IPlatformCache cache, CancellationToken ct) =>
            await cache.GetOrSetAsync("probe-cache", _ => Task.FromResult(FromTheSource), ct: ct));
        await _app.StartAsync();
        _client = new HttpClient { BaseAddress = new Uri(_app.Urls.First()) };

        await ShouldBecomeReadyAsync("the service becomes ready once its dependencies answer");
        _busCheck = (await CheckNamesAsync()).Single(name => name.StartsWith("masstransit", StringComparison.Ordinal));
    }

    [OneTimeTearDown]
    public async Task OneTimeTearDown()
    {
        _client?.Dispose();
        if (_app is not null)
        {
            await _app.DisposeAsync();
        }

        if (_postgres is not null)
        {
            await _postgres.DisposeAsync();
        }

        if (_redis is not null)
        {
            await _redis.DisposeAsync();
        }

        if (_rabbitMq is not null)
        {
            await _rabbitMq.DisposeAsync();
        }
    }

    [Test]
    public async Task Ready_ShouldCheckEveryDependencyThePlatformWired()
    {
        var response = await _client.GetAsync("/ready");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await CheckNamesAsync()).Should().BeEquivalentTo(
            DatabaseReadinessCheckExtensions.Name, RedisReadinessCheck.Name, _busCheck, OutboxReadinessOptions.CheckName);
    }

    [Test]
    public Task DatabaseStopped_ShouldMakeTheServiceUnready_UntilItIsBack()
        => ShouldBeUnreadyWhileDown(DatabaseReadinessCheckExtensions.Name, _postgres.StopAsync, _postgres.StartAsync,
            whileDown: async () =>
            {
                TestLog.Assert("a request that reads the database: 503 with Retry-After");
                await ShouldBeServiceUnavailableAsync("/probe/database");
            });

    [Test]
    public Task DatabaseHanging_ShouldMakeTheServiceUnready_WithinTheCheckTimeout()
        => ShouldBeUnreadyWhileDown(DatabaseReadinessCheckExtensions.Name, _postgres.PauseAsync, _postgres.UnpauseAsync, hangs: true);

    [Test]
    public Task RedisStopped_ShouldMakeTheServiceUnready_UntilItIsBack()
        => ShouldBeUnreadyWhileDown(RedisReadinessCheck.Name, _redis.StopAsync, _redis.StartAsync,
            whileDown: async () =>
            {
                TestLog.Assert("a session read: 503 with Retry-After; a cached read: served from its source");
                await ShouldBeServiceUnavailableAsync("/probe/session");
                var cached = await _client.GetAsync("/probe/cache");
                cached.StatusCode.Should().Be(HttpStatusCode.OK, await cached.Content.ReadAsStringAsync());
                (await cached.Content.ReadAsStringAsync()).Should().Be(FromTheSource);
            });

    [Test]
    public Task RedisHanging_ShouldMakeTheServiceUnready_WithinTheCheckTimeout()
        => ShouldBeUnreadyWhileDown(RedisReadinessCheck.Name, _redis.PauseAsync, _redis.UnpauseAsync, hangs: true);

    [Test]
    public async Task BrokerStopped_ShouldShowTheBusAndTheOutboxDegraded_ButKeepTheServiceReady()
    {
        TestLog.Arrange("a ready service with a consumer; then the broker stops and the service publishes an event");
        await _rabbitMq.StopAsync();
        try
        {
            await PublishThroughTheOutboxAsync();

            TestLog.Act("the orchestrator probes readiness");
            var degraded = await Eventually.TrueAsync(async () =>
                await StatusOfAsync(_busCheck) == "Degraded" && await StatusOfAsync(OutboxReadinessOptions.CheckName) == "Degraded",
                Recovery);
            var response = await _client.GetAsync("/ready");

            TestLog.Assert("still ready (200) — the outbox holds the event — with the bus and the waiting outbox degraded");
            degraded.Should().BeTrue("a failing bus and an event older than the outbox limit are reported, as soft dependencies");
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString()
                .Should().Be("degraded");
        }
        finally
        {
            await _rabbitMq.StartAsync();
        }

        TestLog.Assert("the bus is healthy again and the event has left the outbox once the broker is back");
        (await Eventually.TrueAsync(async () =>
            await StatusOfAsync(_busCheck) == "Healthy" && await StatusOfAsync(OutboxReadinessOptions.CheckName) == "Healthy",
            Recovery)).Should().BeTrue("the bus reconnects and the outbox delivers");
    }

    private async Task PublishThroughTheOutboxAsync()
    {
        await using var scope = _app.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IPublishEndpoint>().Publish(new IdleMessage());
        await scope.ServiceProvider.GetRequiredService<TestDbContext>().SaveChangesAsync();
    }

    private async Task ShouldBeServiceUnavailableAsync(string path)
    {
        var response = await _client.GetAsync(path);

        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable, await response.Content.ReadAsStringAsync());
        response.Headers.RetryAfter!.Delta.Should().Be(GlobalExceptionHandler.TransientFailureRetryAfter);
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errorCode").GetString()
            .Should().Be("General.ServiceUnavailable");
    }

    private async Task ShouldBeUnreadyWhileDown(
        string check, Func<CancellationToken, Task> breakIt, Func<CancellationToken, Task> restoreIt, bool hangs = false,
        Func<Task>? whileDown = null)
    {
        TestLog.Arrange($"a ready service; then its {check} dependency {(hangs ? "hangs" : "stops")}");
        await breakIt(CancellationToken.None);
        try
        {
            TestLog.Act("the orchestrator probes readiness and liveness");
            var probe = Stopwatch.StartNew();
            var unready = await Eventually.TrueAsync(async () => await StatusOfAsync(check) is { } status && status != "Healthy", Recovery);
            probe.Stop();
            var problem = await _client.GetAsync("/ready");
            var health = await _client.GetAsync("/health");

            TestLog.Assert("unready (503, the failed check named), alive (200)");
            unready.Should().BeTrue($"the {check} check fails while its dependency is down");
            problem.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
            (await problem.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errorCode").GetString()
                .Should().Be("General.ServiceUnavailable");
            health.StatusCode.Should().Be(HttpStatusCode.OK, "liveness never depends on a dependency");
            if (hangs)
            {
                probe.Elapsed.Should().BeLessThan(HealthCheckExtensions.CheckTimeout * 3,
                    "a hung dependency is cut off by the per-check timeout");
            }

            if (whileDown is not null)
            {
                await whileDown();
            }
        }
        finally
        {
            await restoreIt(CancellationToken.None);
        }

        TestLog.Assert("ready again once the dependency is back");
        await ShouldBecomeReadyAsync($"the service recovers when {check} answers again");
    }

    private async Task ShouldBecomeReadyAsync(string because)
    {
        var last = string.Empty;
        var ready = await Eventually.TrueAsync(async () =>
        {
            var response = await _client.GetAsync("/ready");
            last = await response.Content.ReadAsStringAsync();
            return response.IsSuccessStatusCode;
        }, Recovery);

        ready.Should().BeTrue($"{because}; the last /ready answered {last}");
    }

    private async Task<string?> StatusOfAsync(string check)
    {
        var text = await (await _client.GetAsync("/ready")).Content.ReadAsStringAsync();
        var body = JsonDocument.Parse(text).RootElement;
        if (!body.TryGetProperty("checks", out var checks))
        {
            Assert.Fail($"/ready answered without its checks: {text}");
        }

        return checks.EnumerateArray()
            .Where(c => c.GetProperty("name").GetString() == check)
            .Select(c => c.GetProperty("status").GetString())
            .SingleOrDefault();
    }

    private async Task<IReadOnlyList<string>> CheckNamesAsync()
    {
        var body = await (await _client.GetAsync("/ready")).Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("checks").EnumerateArray().Select(c => c.GetProperty("name").GetString()!).ToList();
    }

    /// <summary>A consumer that gives the bus a receive endpoint, as every consuming service has.</summary>
    private sealed class IdleConsumer : IConsumer<IdleMessage>
    {
        public Task Consume(ConsumeContext<IdleMessage> context) => Task.CompletedTask;
    }

    public sealed record IdleMessage;

    /// <summary>A free host port, so a restarted container comes back on the same address.</summary>
    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
