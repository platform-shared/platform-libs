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
using Platform.Shared.Web;

namespace Platform.Shared.Tests.Web;

/// <summary>
/// Verifies the rate limiter: write requests (POST/PUT/DELETE) on /api paths are
/// limited by a fixed window; read requests (GET) are not limited; limits are read
/// from configuration.
/// </summary>
[TestFixture]
public class RateLimitingTests
{
    private WebApplication BuildApp(int permitLimit = 2, int windowSeconds = 60)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["RateLimiting:PermitLimit"] = permitLimit.ToString(),
                ["RateLimiting:WindowSeconds"] = windowSeconds.ToString()
            })
            .Build();

        builder.Services.AddPlatformWeb();
        builder.Services.AddPlatformRateLimiting(config);

        var app = builder.Build();
        app.UsePlatformWeb();
        app.UsePlatformRateLimiting();

        app.MapGet("/api/read", () => Results.Ok());
        app.MapPost("/api/write", () => Results.Ok());
        app.MapPost("/not-api/write", () => Results.Ok());

        return app;
    }

    [Test]
    public async Task WriteRequests_WithinLimit_ShouldSucceed()
    {
        await using var app = BuildApp(permitLimit: 3);
        await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

        for (var i = 0; i < 3; i++)
        {
            var response = await client.PostAsync("/api/write", null);
            response.StatusCode.Should().Be(HttpStatusCode.OK);
        }
    }

    [Test]
    public async Task WriteRequests_ExceedingLimit_ShouldReturn429()
    {
        await using var app = BuildApp(permitLimit: 2);
        await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

        await client.PostAsync("/api/write", null);
        await client.PostAsync("/api/write", null);

        var third = await client.PostAsync("/api/write", null);
        third.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
    }

    [Test]
    public async Task Rejection_ShouldSayWhenToRetry_InAProblemBody()
    {
        await using var app = BuildApp(permitLimit: 1, windowSeconds: 30);
        await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

        await client.PostAsync("/api/write", null);
        var rejected = await client.PostAsync("/api/write", null);

        rejected.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        rejected.Headers.RetryAfter!.Delta.Should().BeGreaterThan(TimeSpan.Zero)
            .And.BeLessThanOrEqualTo(TimeSpan.FromSeconds(30), "the client waits until the window resets, no longer");
        var body = await rejected.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("errorCode").GetString().Should().Be("General.TooManyRequests");
        body.GetProperty("traceId").GetString().Should().NotBeNullOrEmpty();
    }

    [Test]
    public async Task ReadRequests_ShouldNotBeLimited()
    {
        await using var app = BuildApp(permitLimit: 1);
        await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

        // Exhaust the write limit, then confirm reads are unaffected.
        await client.PostAsync("/api/write", null);

        for (var i = 0; i < 10; i++)
        {
            var response = await client.GetAsync("/api/read");
            response.StatusCode.Should().Be(HttpStatusCode.OK);
        }
    }

    [Test]
    public async Task NonApiWriteRequests_ShouldNotBeLimited()
    {
        await using var app = BuildApp(permitLimit: 1);
        await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

        // A POST outside /api is not rate-limited.
        for (var i = 0; i < 5; i++)
        {
            var response = await client.PostAsync("/not-api/write", null);
            response.StatusCode.Should().Be(HttpStatusCode.OK);
        }
    }
}
