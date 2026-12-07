using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using MassTransit;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NUnit.Framework;
using Platform.Shared.Infrastructure.Persistence;
using Platform.Shared.Kernel.Primitives;
using Platform.Shared.Messaging;
using Platform.Shared.Testing;

namespace Platform.Shared.IntegrationTests;

/// <summary>
/// Proves the consumer retry policy against a real RabbitMQ broker, with the ladder taken from configuration
/// (<c>Messaging:Retry:Intervals</c>) the way a service sets it: a transient failure is retried until it
/// succeeds; a permanent one uses up exactly the configured retries, faults and lands in the endpoint's
/// <c>_error</c> queue; a message moved back from there once its cause is gone is handled again, once, though the
/// consumer's inbox saw its id; a domain rejection is not retried; a bad ladder stops the service at startup.
/// </summary>
[TestFixture]
public sealed class ConsumerRetryTests
{
    // Two retries, short enough for a test; the count of entries is the count of retries.
    private static readonly string[] Ladder = ["00:00:00.050", "00:00:00.100"];

    private IHost _host = null!;

    [OneTimeSetUp]
    public async Task OneTimeSetUp()
    {
        _host = BuildHost(new Dictionary<string, string?>
        {
            ["Messaging:Retry:Intervals:0"] = Ladder[0],
            ["Messaging:Retry:Intervals:1"] = Ladder[1]
        });
        await _host.StartAsync();
    }

    [OneTimeTearDown]
    public async Task OneTimeTearDown()
    {
        if (_host is not null)
        {
            await _host.StopAsync();
            _host.Dispose();
        }
    }

    private static IHost BuildHost(Dictionary<string, string?> settings)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.AddInMemoryCollection(settings);

        // The consumer failures here are provoked, so the bus's own fault logs would be noise.
        builder.Logging.AddPlatformTestLogging("MassTransit");
        builder.Configuration["RabbitMQ:Host"] = IntegrationTestFixture.RabbitMqConnectionString;
        builder.Services.AddDbContext<TestDbContext>(o => o.UsePlatformNpgsql(IntegrationTestFixture.ConnectionString));
        builder.Services.AddPlatformMassTransitConsumers<TestDbContext>(builder.Configuration, bus =>
        {
            bus.AddConsumer<FlakyConsumer>();
            bus.AddConsumer<BrokenConsumer>();
            bus.AddConsumer<RecoveringConsumer>();
            bus.AddConsumer<RejectingConsumer>();
            bus.AddConsumer<FaultRecorder>();
        });

        // Publish only once every queue is bound, or the first messages would have nowhere to go.
        builder.Services.Configure<MassTransitHostOptions>(o => o.WaitUntilStarted = true);
        return builder.Build();
    }

    private Task PublishAsync<T>(T message) where T : class
        => _host.Services.GetRequiredService<IBus>().Publish(message);

    [Test]
    public async Task TransientFailure_ShouldBeRetried_UntilItSucceeds()
    {
        TestLog.Arrange("a consumer that fails twice; a ladder of two retries");
        var id = Guid.NewGuid();

        TestLog.Act("publish one message");
        await PublishAsync(new FlakyMessage(id, FailTimes: 2));

        TestLog.Assert("it succeeds on the third attempt");
        (await Eventually.TrueAsync(() => FlakyConsumer.Succeeded.ContainsKey(id))).Should().BeTrue();
        Attempts.Of(id).Should().Be(3, "two failures, then the second retry succeeds");
    }

    [Test]
    public async Task PermanentFailure_ShouldUseUpTheConfiguredRetries_ThenLandInTheErrorQueue()
    {
        TestLog.Arrange("a consumer that always fails; a ladder of two retries");
        var id = Guid.NewGuid();

        TestLog.Act("publish one message");
        await PublishAsync(new BrokenMessage(id));

        TestLog.Assert("three attempts, a Fault, the message kept in the _error queue");
        (await Eventually.TrueAsync(() => FaultRecorder.Faulted.ContainsKey(id))).Should().BeTrue("MassTransit gives up and publishes a Fault");
        Attempts.Of(id).Should().Be(1 + Ladder.Length, "one delivery plus one retry per configured interval");
        (await Eventually.TrueAsync(async () => await ErrorQueueDepthAsync<BrokenConsumer>() > 0, TimeSpan.FromSeconds(30)))
            .Should().BeTrue("the exhausted message is kept in the endpoint's _error queue for an operator");
    }

    [Test]
    public async Task AMessageMovedBackFromTheErrorQueue_ShouldBeHandledAgain_Once()
    {
        TestLog.Arrange("a consumer whose dependency is down: its message uses up the retries and lands in _error");
        var id = Guid.NewGuid();
        RecoveringConsumer.Down[id] = true;
        await PublishAsync(new RecoveringMessage(id));
        (await Eventually.TrueAsync(() => FaultRecorder.Faulted.ContainsKey(id))).Should().BeTrue();
        (await Eventually.TrueAsync(async () => await ErrorQueueDepthAsync<RecoveringConsumer>() > 0, TimeSpan.FromSeconds(30)))
            .Should().BeTrue();

        TestLog.Act("the dependency is back; an operator moves the message back, as the management UI's Move messages does");
        RecoveringConsumer.Down.TryRemove(id, out _);
        await MoveBackFromTheErrorQueueAsync<RecoveringConsumer>();

        TestLog.Assert("handled - once, though the consumer's inbox saw its id when it failed");
        (await Eventually.TrueAsync(() => RecoveringConsumer.Handled.ContainsKey(id), TimeSpan.FromSeconds(30)))
            .Should().BeTrue("the inbox keeps no mark of a delivery whose handling failed");
        (await Eventually.TrueAsync(async () => await ErrorQueueDepthAsync<RecoveringConsumer>() == 0, TimeSpan.FromSeconds(30)))
            .Should().BeTrue("the move empties the _error queue");
        RecoveringConsumer.Handled[id].Should().Be(1);
        Attempts.Of(id).Should().Be(1 + Ladder.Length + 1, "the first delivery, its retries, then the one moved back");
    }

    [Test]
    public async Task DomainRejection_ShouldNotBeRetried()
    {
        TestLog.Arrange("a consumer that rejects with a DomainException");
        var id = Guid.NewGuid();

        TestLog.Act("publish one message");
        await PublishAsync(new RejectedMessage(id));

        TestLog.Assert("one attempt, then a Fault — no retry");
        (await Eventually.TrueAsync(() => FaultRecorder.Faulted.ContainsKey(id))).Should().BeTrue();
        Attempts.Of(id).Should().Be(1, "a broken business rule fails the same way every time");
    }

    [Test]
    public async Task InvalidLadder_ShouldStopTheServiceAtStartup()
    {
        TestLog.Arrange("a ladder entry of five minutes, above the one-minute cap");
        using var host = BuildHost(new Dictionary<string, string?> { ["Messaging:Retry:Intervals:0"] = "00:05:00" });

        TestLog.Act("start the service");
        var act = () => host.StartAsync();

        TestLog.Assert("startup fails, naming Messaging:Retry:Intervals");
        (await act.Should().ThrowAsync<Exception>()).Which.ToString().Should().Contain("Messaging:Retry:Intervals");
    }

    /// <summary>Messages in the consumer's <c>_error</c> queue, read from the RabbitMQ management API.</summary>
    private static async Task<int> ErrorQueueDepthAsync<TConsumer>() where TConsumer : class, IConsumer
    {
        using var http = ManagementApi();
        var response = await http.GetAsync($"/api/queues/%2F/{Uri.EscapeDataString(QueueOf<TConsumer>() + "_error")}");
        if (!response.IsSuccessStatusCode)
        {
            return 0;
        }

        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.TryGetProperty("messages", out var messages) && messages.ValueKind == JsonValueKind.Number
            ? messages.GetInt32()
            : 0;
    }

    /// <summary>
    /// The management UI's "Move messages" of an <c>_error</c> queue: a dynamic shovel moving what the queue holds back
    /// to the consumer's queue, as it is (the message's id and headers), then deleting itself.
    /// </summary>
    private static async Task MoveBackFromTheErrorQueueAsync<TConsumer>() where TConsumer : class, IConsumer
    {
        var queue = QueueOf<TConsumer>();
        var shovel = new
        {
            value = new Dictionary<string, object>
            {
                ["src-uri"] = "amqp:///%2F",
                ["src-queue"] = queue + "_error",
                ["dest-uri"] = "amqp:///%2F",
                ["dest-queue"] = queue,
                ["add-forward-headers"] = false,
                ["ack-mode"] = "on-confirm",
                ["src-delete-after"] = "queue-length"
            }
        };
        using var http = ManagementApi();
        var response = await http.PutAsync(
            $"/api/parameters/shovel/%2F/{Uri.EscapeDataString("Move from " + queue)}",
            new StringContent(JsonSerializer.Serialize(shovel), Encoding.UTF8, "application/json"));
        response.EnsureSuccessStatusCode();
    }

    private static string QueueOf<TConsumer>() where TConsumer : class, IConsumer
        => new DefaultEndpointNameFormatter(includeNamespace: true).Consumer<TConsumer>();

    private static HttpClient ManagementApi()
    {
        var http = new HttpClient { BaseAddress = IntegrationTestFixture.RabbitMqManagementUri };
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(
            Encoding.ASCII.GetBytes($"{IntegrationTestFixture.BrokerUser}:{IntegrationTestFixture.BrokerPassword}")));
        return http;
    }
}

public sealed record FlakyMessage(Guid Id, int FailTimes);

public sealed record BrokenMessage(Guid Id);

public sealed record RejectedMessage(Guid Id);

public sealed record RecoveringMessage(Guid Id);

/// <summary>How many times each message reached its consumer.</summary>
internal static class Attempts
{
    private static readonly ConcurrentDictionary<Guid, int> Counts = new();

    public static int Record(Guid id) => Counts.AddOrUpdate(id, 1, (_, count) => count + 1);

    public static int Of(Guid id) => Counts.GetValueOrDefault(id);
}

public sealed class FlakyConsumer : IConsumer<FlakyMessage>
{
    public static readonly ConcurrentDictionary<Guid, bool> Succeeded = new();

    public Task Consume(ConsumeContext<FlakyMessage> context)
    {
        if (Attempts.Record(context.Message.Id) <= context.Message.FailTimes)
        {
            throw new InvalidOperationException("A dependency blipped.");
        }

        Succeeded[context.Message.Id] = true;
        return Task.CompletedTask;
    }
}

public sealed class BrokenConsumer : IConsumer<BrokenMessage>
{
    public Task Consume(ConsumeContext<BrokenMessage> context)
    {
        Attempts.Record(context.Message.Id);
        throw new InvalidOperationException("The dependency is down.");
    }
}

/// <summary>A consumer that fails while its dependency is down for a message, and handles it once it is back.</summary>
public sealed class RecoveringConsumer : IConsumer<RecoveringMessage>
{
    public static readonly ConcurrentDictionary<Guid, bool> Down = new();

    public static readonly ConcurrentDictionary<Guid, int> Handled = new();

    public Task Consume(ConsumeContext<RecoveringMessage> context)
    {
        Attempts.Record(context.Message.Id);
        if (Down.ContainsKey(context.Message.Id))
        {
            throw new InvalidOperationException("The dependency is down.");
        }

        Handled.AddOrUpdate(context.Message.Id, 1, (_, count) => count + 1);
        return Task.CompletedTask;
    }
}

public sealed class RejectingConsumer : IConsumer<RejectedMessage>
{
    public Task Consume(ConsumeContext<RejectedMessage> context)
    {
        Attempts.Record(context.Message.Id);
        throw new DomainException("Sample.Rejected", "A business rule rejects this message.");
    }
}

public sealed class FaultRecorder
    : IConsumer<Fault<BrokenMessage>>, IConsumer<Fault<RejectedMessage>>, IConsumer<Fault<RecoveringMessage>>
{
    public static readonly ConcurrentDictionary<Guid, bool> Faulted = new();

    public Task Consume(ConsumeContext<Fault<BrokenMessage>> context)
    {
        Faulted[context.Message.Message.Id] = true;
        return Task.CompletedTask;
    }

    public Task Consume(ConsumeContext<Fault<RecoveringMessage>> context)
    {
        Faulted[context.Message.Message.Id] = true;
        return Task.CompletedTask;
    }

    public Task Consume(ConsumeContext<Fault<RejectedMessage>> context)
    {
        Faulted[context.Message.Message.Id] = true;
        return Task.CompletedTask;
    }
}
