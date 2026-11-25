using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using Platform.Shared.Testing;
using Platform.Shared.Web;

namespace Platform.Shared.Tests.Web;

/// <summary>
/// <see cref="RequestLimits"/> on a real Kestrel, as a service wires it (<c>AddPlatformWeb</c>, <c>UsePlatformWeb</c>):
/// a body past the default limit is a 413 problem, a route that declares a larger limit takes more, and Kestrel's own
/// key, when a deployment sets it, is the limit instead of the platform's default.
/// </summary>
[TestFixture]
public sealed class RequestLimitsTests
{
    private const long DeclaredLimit = 4 * RequestLimits.DefaultBodyBytes;
    private WebApplication _app = null!;
    private HttpClient _client = null!;

    [OneTimeSetUp]
    public async Task OneTimeSetUp()
    {
        _app = await StartAsync();
        _client = new HttpClient { BaseAddress = new Uri(_app.Urls.First()) };
    }

    [OneTimeTearDown]
    public async Task OneTimeTearDown()
    {
        _client.Dispose();
        await _app.DisposeAsync();
    }

    [Test]
    public async Task BodyWithinTheDefault_ShouldBeAccepted()
    {
        using var response = await _client.PostAsync("/default", JsonOf(RequestLimits.DefaultBodyBytes - 1024));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Test]
    public async Task BodyPastTheDefault_ShouldBeRefusedAsPayloadTooLarge()
    {
        using var response = await _client.PostAsync("/default", JsonOf(RequestLimits.DefaultBodyBytes + 1024));

        response.StatusCode.Should().Be(HttpStatusCode.RequestEntityTooLarge);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        problem.RootElement.GetProperty("errorCode").GetString().Should().Be("General.PayloadTooLarge");
    }

    [Test]
    public async Task RouteDeclaringMore_ShouldTakeABodyPastTheDefault()
    {
        using var response = await _client.PostAsync("/declared", JsonOf(2 * RequestLimits.DefaultBodyBytes));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Test]
    public async Task RouteDeclaringMore_ShouldRefuseABodyPastItsOwnLimit()
    {
        using var response = await _client.PostAsync("/declared", JsonOf(DeclaredLimit + 1024));

        response.StatusCode.Should().Be(HttpStatusCode.RequestEntityTooLarge);
    }

    [Test]
    public async Task KestrelsOwnKey_ShouldSetTheLimit_OverThePlatformsDefault()
    {
        // A deployment that needs another limit says so in Kestrel's standard key; the platform's value is the default.
        const long ConfiguredLimit = 2 * RequestLimits.DefaultBodyBytes;
        await using var app = await StartAsync(("Kestrel:Limits:MaxRequestBodySize", ConfiguredLimit.ToString(CultureInfo.InvariantCulture)));
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

        using var past = await client.PostAsync("/default", JsonOf(RequestLimits.DefaultBodyBytes + 1024));
        using var beyond = await client.PostAsync("/default", JsonOf(ConfiguredLimit + 1024));

        past.StatusCode.Should().Be(HttpStatusCode.OK, "the configured limit is above the platform's default");
        beyond.StatusCode.Should().Be(HttpStatusCode.RequestEntityTooLarge);
    }

    /// <summary>A process wired as a service wires it, with <paramref name="settings"/> as its configuration.</summary>
    private static async Task<WebApplication> StartAsync(params (string Key, string Value)[] settings)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
        builder.Configuration.AddInMemoryCollection(settings.Select(s => KeyValuePair.Create(s.Key, (string?)s.Value)));
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.AddPlatformTestLogging(typeof(GlobalExceptionHandler).FullName!);
        builder.Services.AddPlatformJson();
        builder.Services.AddPlatformWeb();

        var app = builder.Build();
        app.UsePlatformWeb();
        app.MapPost("/default", (JsonElement body) => Results.Ok());
        app.MapPost("/declared", (JsonElement body) => Results.Ok())
            .WithMetadata(new RequestSizeLimitAttribute(DeclaredLimit));

        await app.StartAsync();
        return app;
    }

    /// <summary>A JSON string of about <paramref name="bytes"/> bytes.</summary>
    private static StringContent JsonOf(long bytes) =>
        new($"\"{new string('a', (int)bytes - 2)}\"", Encoding.UTF8, "application/json");
}
