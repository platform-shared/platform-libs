using System.Net;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using Platform.Shared.Testing;
using Platform.Shared.Web;

namespace Platform.Shared.Tests.Web;

/// <summary>
/// <see cref="RequestLimits"/> on a real Kestrel, as a service wires it (<c>AddPlatformWeb</c>, <c>UsePlatformWeb</c>):
/// a body past the default limit is a 413 problem, a route that declares a larger limit takes more.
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
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.AddPlatformTestLogging(typeof(GlobalExceptionHandler).FullName!);
        builder.Services.AddPlatformJson();
        builder.Services.AddPlatformWeb();

        _app = builder.Build();
        _app.UsePlatformWeb();
        _app.MapPost("/default", (JsonElement body) => Results.Ok());
        _app.MapPost("/declared", (JsonElement body) => Results.Ok())
            .WithMetadata(new RequestSizeLimitAttribute(DeclaredLimit));

        await _app.StartAsync();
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

    /// <summary>A JSON string of about <paramref name="bytes"/> bytes.</summary>
    private static StringContent JsonOf(long bytes) =>
        new($"\"{new string('a', (int)bytes - 2)}\"", Encoding.UTF8, "application/json");
}
