using System.Net;
using FluentAssertions;
using NUnit.Framework;
using Platform.Shared.Bff;
using Platform.Shared.Security;
using Platform.Shared.Testing;

namespace Platform.Shared.IntegrationTests.Bff;

/// <summary>
/// An application that requires an admin: the sign-in asks the identity provider for the admin scope, a session without
/// it is refused 403 everywhere a session is required, one with it passes — by the scopes of the token it holds now, a
/// refreshed one's from the next request on; no session is still a 401.
/// </summary>
[TestFixture]
public sealed class BffAdminTests
{
    private static readonly BffApplication AdminApplication = new()
    {
        Name = "bff-admin-tests",
        SessionCookieName = "bff-admin-tests.session",
        RequiresAdmin = true
    };

    private BffTestHost _host = null!;

    [OneTimeSetUp]
    public async Task StartAsync() =>
        _host = await BffTestHost.StartAsync(new BffTestHostOptions { Application = AdminApplication });

    [OneTimeTearDown]
    public async Task StopAsync() => await _host.DisposeAsync();

    [SetUp]
    public void ResetIdentityProvider() => _host.Identity.Reset();

    [Test]
    public async Task AfterARefresh_TheScopesOfTheNewToken_ShouldDecide()
    {
        TestLog.Arrange("an admin's session whose access token is due; the refresh brings a token without the admin scope");
        _host.Identity.AccessTokenAtRefresh = BffTestHost.AccessTokenExpiringAt(DateTimeOffset.UtcNow.AddHours(1), scope: "openid profile");
        var admin = BffTestHost.AccessTokenExpiringAt(
            DateTimeOffset.UtcNow.AddSeconds(10), scope: $"openid profile {PlatformAdminRequirement.RequiredScope}");
        using var browser = _host.Browser(await _host.SeedSessionAsync(admin, DateTimeOffset.UtcNow.AddSeconds(10)));

        TestLog.Act("two calls: the first refreshes the token, the second is read with the new one");
        var first = await browser.GetApiAsync("api/echo");
        var second = await browser.GetApiAsync("api/echo");

        TestLog.Assert("the first passes on the old token's scopes, the second is refused on the new one's");
        first.StatusCode.Should().Be(HttpStatusCode.OK, await first.Content.ReadAsStringAsync());
        second.StatusCode.Should().Be(HttpStatusCode.Forbidden, await second.Content.ReadAsStringAsync());
    }

    [Test]
    public async Task TheSignIn_ShouldAskForTheAdminScope()
    {
        using var browser = _host.Browser();

        var login = await browser.Client.GetAsync(new Uri("login", UriKind.Relative));

        login.StatusCode.Should().Be(HttpStatusCode.Redirect, await login.Content.ReadAsStringAsync());
        Uri.UnescapeDataString(login.Headers.Location!.Query).Should().Contain(PlatformAdminRequirement.RequiredScope);
    }

    [Test]
    public async Task ASessionWithoutTheAdminScope_ShouldBeForbidden()
    {
        var token = BffTestHost.AccessTokenExpiringAt(DateTimeOffset.UtcNow.AddHours(1), scope: "openid profile");
        using var browser = _host.Browser(await _host.SeedSessionAsync(token, DateTimeOffset.UtcNow.AddHours(1)));

        var response = await browser.GetApiAsync("api/echo");

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden, await response.Content.ReadAsStringAsync());
    }

    [Test]
    public async Task ASessionWithTheAdminScope_ShouldReachTheService()
    {
        var token = BffTestHost.AccessTokenExpiringAt(
            DateTimeOffset.UtcNow.AddHours(1), scope: $"openid profile {PlatformAdminRequirement.RequiredScope}");
        using var browser = _host.Browser(await _host.SeedSessionAsync(token, DateTimeOffset.UtcNow.AddHours(1)));

        var response = await browser.GetApiAsync("api/echo");

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        (await response.Content.ReadAsStringAsync()).Should().Be($"Bearer {token}");
    }

    [Test]
    public async Task ACallWithoutASession_ShouldStillBeUnauthorized()
    {
        using var browser = _host.Browser();

        var response = await browser.GetApiAsync("api/echo");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
