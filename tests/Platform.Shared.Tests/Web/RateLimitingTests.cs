using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Platform.Shared.Testing;
using Platform.Shared.Web;

namespace Platform.Shared.Tests.Web;

/// <summary>
/// Verifies the rate limiter: writes (POST/PUT/PATCH/DELETE) and reads (GET/HEAD) on /api paths each have a fixed
/// window of their own, counted apart; other paths are not limited; limits are read from configuration.
/// </summary>
[TestFixture]
public class RateLimitingTests
{
    private WebApplication BuildApp(int permitLimit = 2, int windowSeconds = 60, int readPermitLimit = 100)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.AddPlatformTestLogging();

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["RateLimiting:PermitLimit"] = permitLimit.ToString(CultureInfo.InvariantCulture),
                ["RateLimiting:WindowSeconds"] = windowSeconds.ToString(CultureInfo.InvariantCulture),
                ["RateLimiting:ReadPermitLimit"] = readPermitLimit.ToString(CultureInfo.InvariantCulture),
                ["RateLimiting:ReadWindowSeconds"] = windowSeconds.ToString(CultureInfo.InvariantCulture)
            })
            .Build();

        builder.Services.AddSingleton<IStartupFilter, AddressFromHeader>();
        builder.Services.AddPlatformWeb();
        builder.Services.AddPlatformRateLimiting(config);

        var app = builder.Build();
        app.UsePlatformWeb();
        app.UsePlatformRateLimiting();

        app.MapGet("/api/read", () => Results.Ok());
        app.MapPost("/api/write", () => Results.Ok());
        app.MapPatch("/api/write", () => Results.Ok());
        app.MapPost("/not-api/write", () => Results.Ok());

        return app;
    }

    [Test]
    public async Task WriteRequests_WithinLimit_ShouldSucceed()
    {
        TestLog.Arrange("a limit of 3 writes per window");
        await using var app = BuildApp(permitLimit: 3);
        await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

        TestLog.Act("three writes");
        TestLog.Assert("every one succeeds");
        for (var i = 0; i < 3; i++)
        {
            var response = await client.PostAsync("/api/write", null);
            response.StatusCode.Should().Be(HttpStatusCode.OK);
        }
    }

    [Test]
    public async Task WriteRequests_ExceedingLimit_ShouldReturn429()
    {
        TestLog.Arrange("a limit of 2 writes per window");
        await using var app = BuildApp(permitLimit: 2);
        await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

        TestLog.Act("three writes");
        await client.PostAsync("/api/write", null);
        await client.PostAsync("/api/write", null);
        var third = await client.PostAsync("/api/write", null);

        TestLog.Assert("the third is rejected with 429");
        third.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
    }

    [Test]
    public async Task Rejection_ShouldSayWhenToRetry_InAProblemBody()
    {
        TestLog.Arrange("a limit of 1 write per 30-second window");
        await using var app = BuildApp(permitLimit: 1, windowSeconds: 30);
        await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

        TestLog.Act("two writes");
        await client.PostAsync("/api/write", null);
        var rejected = await client.PostAsync("/api/write", null);

        TestLog.Assert("the second is a 429 problem with a Retry-After inside the window");
        rejected.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        rejected.Headers.RetryAfter!.Delta.Should().BeGreaterThan(TimeSpan.Zero)
            .And.BeLessThanOrEqualTo(TimeSpan.FromSeconds(30), "the client waits until the window resets, no longer");
        var body = await rejected.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("errorCode").GetString().Should().Be("General.TooManyRequests");
        body.GetProperty("traceId").GetString().Should().NotBeNullOrEmpty();
    }

    [Test]
    public async Task ReadRequests_ExceedingTheirLimit_ShouldReturn429_WithRetryAfter()
    {
        TestLog.Arrange("a limit of 2 reads per window");
        await using var app = BuildApp(readPermitLimit: 2);
        await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

        TestLog.Act("three reads — a script hammering a search");
        await client.GetAsync("/api/read");
        await client.GetAsync("/api/read");
        var third = await client.GetAsync("/api/read");

        TestLog.Assert("the third is a 429 that says when to retry");
        third.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        third.Headers.RetryAfter!.Delta.Should().BeGreaterThan(TimeSpan.Zero);
    }

    [Test]
    public async Task ReadsAndWrites_ShouldBeCountedApart()
    {
        TestLog.Arrange("a limit of 1 write, used up; reads have their own limit of 5");
        await using var app = BuildApp(permitLimit: 1, readPermitLimit: 5);
        await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
        await client.PostAsync("/api/write", null);

        TestLog.Act("five reads, then one more write");
        var reads = new List<HttpStatusCode>();
        for (var i = 0; i < 5; i++)
        {
            reads.Add((await client.GetAsync("/api/read")).StatusCode);
        }

        var write = await client.PostAsync("/api/write", null);

        TestLog.Assert("the reads pass — the used-up write budget is not theirs; the write is still refused");
        reads.Should().OnlyContain(status => status == HttpStatusCode.OK);
        write.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
    }

    [Test]
    public async Task Patch_ShouldCountAsAWrite()
    {
        await using var app = BuildApp(permitLimit: 1);
        await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

        await client.PostAsync("/api/write", null);
        var patch = await client.PatchAsync("/api/write", null);

        patch.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
    }

    [TestCase("2001:db8:1:2::1", "2001:db8:1:2:ffff:eeee:dddd:9", TestName = "TwoAddressesOfOneIPv6Network_ShouldShareTheLimit")]
    [TestCase("203.0.113.5", "::ffff:203.0.113.5", TestName = "AnIPv4AddressCarriedInIPv6_ShouldShareTheLimitOfTheIPv4Address")]
    public async Task OneNetwork_ShouldShareTheLimit(string first, string second)
    {
        TestLog.Arrange("a limit of 1 write per window, used up from one address of a network");
        await using var app = BuildApp(permitLimit: 1);
        await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
        (await WriteFromAsync(client, first)).Should().Be(HttpStatusCode.OK);

        TestLog.Act("a write from another address of the same network");
        var other = await WriteFromAsync(client, second);

        TestLog.Assert("refused: changing the address inside one's own network is no new budget");
        other.Should().Be(HttpStatusCode.TooManyRequests);
    }

    [TestCase("2001:db8:1:2::1", "2001:db8:1:3::1", TestName = "TwoIPv6Networks_ShouldBeCountedApart")]
    [TestCase("203.0.113.5", "203.0.113.6", TestName = "TwoIPv4Addresses_ShouldBeCountedApart")]
    public async Task TwoNetworks_ShouldBeCountedApart(string first, string second)
    {
        await using var app = BuildApp(permitLimit: 1);
        await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

        var fromFirst = await WriteFromAsync(client, first);
        var fromSecond = await WriteFromAsync(client, second);

        new[] { fromFirst, fromSecond }.Should().OnlyContain(status => status == HttpStatusCode.OK);
    }

    [Test]
    public async Task NonApiWriteRequests_ShouldNotBeLimited()
    {
        TestLog.Arrange("a limit of 1 write");
        await using var app = BuildApp(permitLimit: 1);
        await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

        TestLog.Act("five writes outside /api");
        TestLog.Assert("every one succeeds — only /api is limited");
        for (var i = 0; i < 5; i++)
        {
            var response = await client.PostAsync("/not-api/write", null);
            response.StatusCode.Should().Be(HttpStatusCode.OK);
        }
    }

    /// <summary>
    /// A request that names no client address has no network to be counted by: an error, as a lockout per client network
    /// has it, never one budget every such request shares — they would use it up for each other (a host on Kestrel always
    /// has an address; a test server may not).
    /// </summary>
    [Test]
    public async Task ARequestWithoutAClientAddress_ShouldBeAnError_NeverABudgetItShares()
    {
        await using var app = BuildApp();
        await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

        (await WriteFromAsync(client, NoAddress)).Should().Be(HttpStatusCode.InternalServerError);
    }

    /// <summary>The header naming the address a test request comes from.</summary>
    private const string AddressHeader = "X-Test-Address";

    /// <summary>The header's value for a request that names no address.</summary>
    private const string NoAddress = "none";

    private static async Task<HttpStatusCode> WriteFromAsync(HttpClient client, string address)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/write") { Headers = { { AddressHeader, address } } };
        return (await client.SendAsync(request)).StatusCode;
    }

    /// <summary>
    /// Sets a request's client address from its test header, before anything else of the host runs: every request of a
    /// test comes from the loopback, and a limit counts by the address.
    /// </summary>
    private sealed class AddressFromHeader : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, nextMiddleware) =>
            {
                if (context.Request.Headers.TryGetValue(AddressHeader, out var address))
                {
                    context.Connection.RemoteIpAddress = address == NoAddress ? null : IPAddress.Parse(address.ToString());
                }

                return nextMiddleware(context);
            });
            next(app);
        };
    }
}
