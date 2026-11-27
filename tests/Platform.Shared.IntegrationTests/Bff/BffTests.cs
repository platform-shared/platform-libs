using System.Net;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Platform.Shared.Bff;
using Platform.Shared.Testing;

namespace Platform.Shared.IntegrationTests.Bff;

/// <summary>
/// The BFF package's mechanics through a host built of it alone: the sign-in keeps the tokens behind the cookie's
/// secret, a proxied API call carries the session's token, the CSRF header and a session are required, the sign-out
/// ends the session and revokes its refresh token, a refresh the identity provider refuses ends the session.
/// </summary>
[TestFixture]
public sealed class BffTests
{
    private BffTestHost _host = null!;

    [OneTimeSetUp]
    public async Task StartAsync() => _host = await BffTestHost.StartAsync();

    [OneTimeTearDown]
    public async Task StopAsync() => await _host.DisposeAsync();

    [SetUp]
    public void ResetIdentityProvider() => _host.Identity.Reset();

    [Test]
    public async Task ASignIn_ShouldKeepTheTokensInASessionBehindTheCookiesSecret()
    {
        using var browser = _host.Browser();

        TestLog.Act("the browser goes through the sign-in");
        var callback = await BffTestHost.SignInAsync(browser);

        TestLog.Assert("the cookie holds a secret, and the session under its hash holds the tokens");
        callback.StatusCode.Should().Be(HttpStatusCode.Redirect, await callback.Content.ReadAsStringAsync());
        var session = await _host.SessionOfAsync(browser);
        session.Should().NotBeNull();
        session!.AccessToken.Should().Be(FakeIdentityServer.SignedInAccessToken);
        session.RefreshToken.Should().Be(FakeIdentityServer.SignedInRefreshToken);
        session.StoreKey.Should().Be(SessionSecret.StoreKeyOf(browser.SessionSecret!));
        session.StoreKey.Should().NotBe(browser.SessionSecret);
    }

    [Test]
    public async Task AnApiCall_ShouldReachTheServiceWithTheSessionsToken()
    {
        using var browser = _host.Browser();
        await BffTestHost.SignInAsync(browser);

        var response = await browser.GetApiAsync("api/echo");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).Should().Be($"Bearer {FakeIdentityServer.SignedInAccessToken}");
    }

    [Test]
    public async Task AnApiCallWithoutTheCsrfHeader_ShouldBeRefused()
    {
        using var browser = _host.Browser();
        await BffTestHost.SignInAsync(browser);

        var response = await browser.Client.GetAsync(new Uri("api/echo", UriKind.Relative));

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        ErrorCodeOf(await response.Content.ReadAsStringAsync()).Should().Be(CsrfHeaderMiddleware.ErrorCode);
    }

    [Test]
    public async Task ACallWithoutASession_ShouldBeUnauthorized()
    {
        using var browser = _host.Browser();

        var response = await browser.GetApiAsync("api/echo");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Test]
    public async Task ASignOut_ShouldEndTheSessionAndRevokeItsRefreshToken()
    {
        using var browser = _host.Browser();
        await BffTestHost.SignInAsync(browser);
        var secret = browser.SessionSecret;

        TestLog.Act("the browser signs out");
        var response = await browser.Client.PostAsync(new Uri("logout", UriKind.Relative), content: null);

        TestLog.Assert("the session is gone and its refresh token revoked");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using var scope = _host.Services.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<ISessionStore>().GetAsync(SessionSecret.StoreKeyOf(secret!)))
            .Should().BeNull();
        _host.Identity.RevokedTokens.Should().Contain(FakeIdentityServer.SignedInRefreshToken);
    }

    [Test]
    public async Task ASessionWhoseRefreshTheProviderRefuses_ShouldEnd()
    {
        TestLog.Arrange("a session whose access token is already due, and an identity provider refusing its refresh token");
        _host.Identity.AccessTokenLifetime = TimeSpan.FromSeconds(1);
        using var browser = _host.Browser();
        await BffTestHost.SignInAsync(browser);
        _host.Identity.RejectRefreshTokens = true;

        TestLog.Act("the browser calls the API");
        var response = await browser.GetApiAsync("api/echo");

        TestLog.Assert("401, and the session is gone");
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await _host.SessionOfAsync(browser)).Should().BeNull();
    }

    [Test]
    public async Task ASignInWhoseResponseNamesNoExpiry_ShouldTakeTheAccessTokensOwn()
    {
        var expiresAt = WholeSeconds(DateTimeOffset.UtcNow.AddMinutes(30));
        _host.Identity.OmitExpiresIn = true;
        _host.Identity.AccessTokenAtSignIn = BffTestHost.AccessTokenExpiringAt(expiresAt);
        using var browser = _host.Browser();

        await BffTestHost.SignInAsync(browser);

        (await _host.SessionOfAsync(browser))!.AccessTokenExpiresAtUtc.Should().Be(expiresAt);
    }

    [Test]
    public async Task ASignInWithNoExpiryAnywhere_ShouldFailAsTheProvidersFault()
    {
        TestLog.Arrange("a token response with no expires_in, and an opaque access token");
        _host.Identity.OmitExpiresIn = true;
        using var browser = _host.Browser();

        TestLog.Act("the browser goes through the sign-in");
        var callback = await BffTestHost.SignInAsync(browser);

        TestLog.Assert("502 naming the identity provider, and no session");
        callback.StatusCode.Should().Be(HttpStatusCode.BadGateway);
        ErrorCodeOf(await callback.Content.ReadAsStringAsync()).Should().Be("General.UpstreamFailure");
        browser.SessionSecret.Should().BeNull();
    }

    [Test]
    public async Task ARefreshWhoseResponseNamesNoExpiry_ShouldTakeTheAccessTokensOwn()
    {
        TestLog.Arrange("a session whose access token is due, and a refresh answering a JWT with no expires_in");
        _host.Identity.AccessTokenLifetime = TimeSpan.FromSeconds(1);
        using var browser = _host.Browser();
        await BffTestHost.SignInAsync(browser);
        var expiresAt = WholeSeconds(DateTimeOffset.UtcNow.AddMinutes(30));
        _host.Identity.OmitExpiresIn = true;
        _host.Identity.AccessTokenAtRefresh = BffTestHost.AccessTokenExpiringAt(expiresAt);

        TestLog.Act("the browser calls the API");
        var response = await browser.GetApiAsync("api/echo");

        TestLog.Assert("the session's token expires when the token itself says");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await _host.SessionOfAsync(browser))!.AccessTokenExpiresAtUtc.Should().Be(expiresAt);
    }

    [Test]
    public async Task ARefreshWithNoExpiryAnywhere_ShouldFailAsTheProvidersFault()
    {
        TestLog.Arrange("a session whose access token is due, and a refresh answering an opaque token with no expires_in");
        _host.Identity.AccessTokenLifetime = TimeSpan.FromSeconds(1);
        using var browser = _host.Browser();
        await BffTestHost.SignInAsync(browser);
        _host.Identity.OmitExpiresIn = true;

        TestLog.Act("the browser calls the API");
        var response = await browser.GetApiAsync("api/echo");

        TestLog.Assert("502 naming the identity provider; the session itself stays");
        response.StatusCode.Should().Be(HttpStatusCode.BadGateway);
        ErrorCodeOf(await response.Content.ReadAsStringAsync()).Should().Be("General.UpstreamFailure");
        (await _host.SessionOfAsync(browser)).Should().NotBeNull();
    }

    [Test]
    public async Task ParallelCallsOfASessionWhoseTokenIsDue_ShouldRefreshItOnce()
    {
        TestLog.Arrange("a session whose access token is due; the token a refresh brings lives on");
        _host.Identity.AccessTokenLifetime = TimeSpan.FromSeconds(1);
        using var browser = _host.Browser();
        await BffTestHost.SignInAsync(browser);
        // A refreshed token due at once would rightly be refreshed again by a call arriving after the first refresh.
        _host.Identity.AccessTokenLifetime = TimeSpan.FromHours(1);

        TestLog.Act("a page makes twenty API calls at once");
        var responses = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => browser.GetApiAsync("api/echo")));

        TestLog.Assert("every call carried the refreshed token, one refresh reached the provider, none is left in flight");
        foreach (var response in responses)
        {
            (await response.Content.ReadAsStringAsync()).Should().Be($"Bearer {FakeIdentityServer.RefreshedAccessToken}");
        }

        _host.Identity.RefreshRequests.Should().ContainSingle();
        _host.Services.GetRequiredService<SessionRefreshes>().InFlight.Should().Be(0);
    }

    private static DateTimeOffset WholeSeconds(DateTimeOffset instant) =>
        DateTimeOffset.FromUnixTimeSeconds(instant.ToUnixTimeSeconds());

    private static string? ErrorCodeOf(string body) =>
        JsonDocument.Parse(body).RootElement.GetProperty("errorCode").GetString();
}
