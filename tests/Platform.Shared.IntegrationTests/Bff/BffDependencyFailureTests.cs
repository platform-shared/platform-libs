using System.Net;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using Platform.Shared.Bff;
using Platform.Shared.Testing;
using Platform.Shared.Web;

namespace Platform.Shared.IntegrationTests.Bff;

/// <summary>
/// A BFF whose dependencies fail: an identity provider it cannot reach is an upstream failure, never a sign-out — a
/// refresh is a 502 with the session kept, a sign-out ends the session anyway; a session store it cannot reach is a 503
/// telling when to come back, and the BFF is unready but alive.
/// </summary>
[TestFixture]
public sealed class BffDependencyFailureTests
{
    private const string SessionAccessToken = "access-of-the-session";

    private BffTestHost _identityDown = null!;
    private BffTestHost _redisDown = null!;

    [OneTimeSetUp]
    public async Task StartAsync()
    {
        _identityDown = await BffTestHost.StartAsync(new BffTestHostOptions
        {
            Settings = new Dictionary<string, string?> { ["Bff:Authority"] = BffTestHost.ClosedAddress }
        });
        _redisDown = await BffTestHost.StartAsync(new BffTestHostOptions
        {
            Settings = new Dictionary<string, string?> { ["ConnectionStrings:redis"] = "127.0.0.1:9,connectTimeout=500" }
        });
    }

    [OneTimeTearDown]
    public async Task StopAsync()
    {
        await _redisDown.DisposeAsync();
        await _identityDown.DisposeAsync();
    }

    [Test]
    public async Task ARefreshWithTheIdentityProviderUnreachable_ShouldBe502_AndKeepTheSession()
    {
        TestLog.Arrange("a session whose access token is due; the identity provider cannot be reached");
        var secret = await _identityDown.SeedSessionAsync(SessionAccessToken, DateTimeOffset.UtcNow.AddSeconds(10));
        using var browser = _identityDown.Browser(secret);

        TestLog.Act("the browser calls the API");
        var response = await browser.GetApiAsync("api/echo");

        TestLog.Assert("an upstream failure, not a sign-out: 502 and the session kept");
        await ShouldBeProblemAsync(response, HttpStatusCode.BadGateway, "General.UpstreamFailure");
        (await _identityDown.SessionOfAsync(secret)).Should().NotBeNull();
    }

    [Test]
    public async Task ASignOutWithTheIdentityProviderUnreachable_ShouldStillEndTheSession()
    {
        TestLog.Arrange("a session; the identity provider cannot be reached");
        var secret = await _identityDown.SeedSessionAsync(SessionAccessToken, DateTimeOffset.UtcNow.AddHours(1));
        var session = await _identityDown.SessionOfAsync(secret);
        using var browser = _identityDown.Browser(secret);

        TestLog.Act("the browser signs out");
        var response = await browser.Client.PostAsync(new Uri("logout", UriKind.Relative), content: null);

        TestLog.Assert("signed out here anyway: the session gone, the cookie cleared; the failed revocation a Warning");
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        (await _identityDown.SessionOfAsync(secret)).Should().BeNull();
        response.Headers.GetValues("Set-Cookie").Should()
            .Contain(cookie => cookie.StartsWith($"{_identityDown.App.SessionCookieName}=;", StringComparison.Ordinal));
        _identityDown.Services.GetFakeLogCollector().GetSnapshot().Should().Contain(record =>
            record.Id.Name == nameof(BffLog.RevocationFailed)
            && record.Level == LogLevel.Warning
            && record.StructuredState!.Contains(new KeyValuePair<string, string?>("SessionId", session!.SessionId)));
    }

    [Test]
    public async Task ACallWithTheSessionStoreUnreachable_ShouldBe503_WithRetryAfter()
    {
        using var browser = _redisDown.Browser("any-session-secret");

        var response = await browser.GetApiAsync("api/echo");

        await ShouldBeProblemAsync(response, HttpStatusCode.ServiceUnavailable, "General.ServiceUnavailable");
        response.Headers.RetryAfter!.Delta.Should().Be(GlobalExceptionHandler.TransientFailureRetryAfter);
    }

    [Test]
    public async Task WithTheSessionStoreUnreachable_TheBff_ShouldBeUnready_ButAlive()
    {
        using var browser = _redisDown.Browser();

        var ready = await browser.Client.GetAsync(new Uri("ready", UriKind.Relative));
        var health = await browser.Client.GetAsync(new Uri("health", UriKind.Relative));

        await ShouldBeProblemAsync(ready, HttpStatusCode.ServiceUnavailable, "General.ServiceUnavailable");
        health.StatusCode.Should().Be(HttpStatusCode.OK, "liveness never depends on a dependency");
    }

    private static async Task ShouldBeProblemAsync(HttpResponseMessage response, HttpStatusCode status, string errorCode)
    {
        var body = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(status, body);
        JsonDocument.Parse(body).RootElement.GetProperty("errorCode").GetString().Should().Be(errorCode, body);
    }
}
