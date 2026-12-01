using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using NUnit.Framework;
using OpenIddict.Client;
using Platform.Shared.Bff;
using Platform.Shared.Caching;
using Platform.Shared.Kernel.Primitives;
using Platform.Shared.Kernel.Serialization;
using Platform.Shared.Testing;
using Platform.Shared.Web;
using StackExchange.Redis;

namespace Platform.Shared.IntegrationTests.Bff;

/// <summary>
/// The BFF package's mechanics through a host built of it alone, on a local plain-http address: the sign-in keeps the
/// tokens behind the cookie's secret, with cookies a browser keeps; a proxied API call carries the session's token,
/// refreshed when it is due; the CSRF header and a session are required; the sign-out ends the session, revokes its
/// refresh token and ends the identity provider's own sign-in; a sign-in the provider refuses leads to the app naming
/// why, a refresh it refuses ends the session; the sessions and the key ring live in Redis
/// under the application's name, so a sign-in started on one instance completes on another; the milestones are logged.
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

    // The cookie holds the session's secret; a service knows the person by the token and should never see it.
    [Test]
    public async Task AnApiCall_ShouldReachTheServiceWithoutTheBrowsersCookies()
    {
        using var browser = _host.Browser();
        await BffTestHost.SignInAsync(browser);

        var call = await browser.GetApiAsync("api/headers/cookie");

        call.StatusCode.Should().Be(HttpStatusCode.OK);
        (await call.Content.ReadAsStringAsync()).Should().BeEmpty();
    }

    [Test]
    public async Task AnApiCallWithoutTheCsrfHeader_ShouldBeRefused()
    {
        using var browser = _host.Browser();
        await BffTestHost.SignInAsync(browser);

        var response = await browser.Client.GetAsync(new Uri("api/echo", UriKind.Relative));

        await response.ShouldBeProblemAsync(HttpStatusCode.Forbidden, CsrfHeaderMiddleware.ErrorCode);
    }

    [Test]
    public async Task ACallWithoutASession_ShouldBeUnauthorized()
    {
        using var browser = _host.Browser();

        var response = await browser.GetApiAsync("api/echo");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Test]
    public async Task ASignOut_ShouldEndTheSession_RevokeItsRefreshToken_AndEndTheSignInAtTheIdentityProvider()
    {
        using var browser = _host.Browser();
        await BffTestHost.SignInAsync(browser);
        var secret = browser.SessionSecret;

        TestLog.Act("the browser signs out");
        var response = await browser.Client.PostAsync(new Uri("logout", UriKind.Relative), content: null);

        TestLog.Assert("the session is gone, the cookie cleared, the refresh token revoked; the browser goes to end the sign-in");
        (await _host.SessionOfAsync(secret!)).Should().BeNull();
        ShouldClearTheSessionCookie(response);
        _host.Identity.RevokedTokens.Should().Contain(FakeIdentityServer.SignedInRefreshToken);
        ShouldGoToEndTheSignIn(response);
    }

    // The identity provider's own sign-in (its cookie) outlives the BFF's session: without ending it, "sign in" after
    // "sign out" in the same browser would let the account in again without its password.
    [Test]
    public async Task ASignOut_ShouldComeBackToTheApp_OnceTheIdentityProviderEndedTheSignIn()
    {
        using var browser = _host.Browser();
        await BffTestHost.SignInAsync(browser);

        TestLog.Act("the browser signs out and follows the identity provider back");
        var back = await BffTestHost.SignOutAsync(browser);

        TestLog.Assert("the provider ended the sign-in of this client, sending the browser to the BFF, which leads to the app");
        var ended = _host.Identity.EndSessionRequests.Should().ContainSingle().Subject;
        ended.ClientId.Should().Be(BffTestHost.ClientId);
        ended.PostLogoutRedirectUri.Should().Be(_host.PostLogoutRedirectUri.AbsoluteUri);
        back.StatusCode.Should().Be(HttpStatusCode.Redirect, await back.Content.ReadAsStringAsync());
        back.Headers.Location!.OriginalString.Should().Be("/");
    }

    [Test]
    public async Task ASignOutWithoutASession_ShouldStillEndTheSignInAtTheIdentityProvider()
    {
        using var browser = _host.Browser();

        var response = await browser.Client.PostAsync(new Uri("logout", UriKind.Relative), content: null);

        ShouldGoToEndTheSignIn(response);
    }

    [Test]
    public async Task AnAppThatSignsInAnewEachTime_ShouldAskTheProviderForIt_AndTakeTheSignInItMade()
    {
        TestLog.Arrange("an app that signs in anew each time");
        await using var host = await BffTestHost.StartAsync(
            new BffTestHostOptions { Application = BffTestHost.Application with { SignsInAnewEachTime = true } });
        using var browser = host.Browser();

        TestLog.Act("the browser goes through the sign-in; the provider signs the person in there and then");
        var callback = await BffTestHost.SignInAsync(browser);

        TestLog.Assert("the provider was asked for a sign-in made anew; the app's root, and the session");
        host.Identity.AuthorizationPrompts.Should().Equal("login");
        callback.Headers.Location!.OriginalString.Should().Be("/");
        (await host.SessionOfAsync(browser)).Should().NotBeNull();
    }

    [Test]
    public async Task AnAppThatSignsInAnewEachTime_ShouldRefuseASignInTheProviderHeldFromBefore()
    {
        TestLog.Arrange("an app that signs in anew each time, and a provider answering with a sign-in it made an hour ago");
        await using var host = await BffTestHost.StartAsync(
            new BffTestHostOptions { Application = BffTestHost.Application with { SignsInAnewEachTime = true } });
        host.Identity.SignedInAt = TimeProvider.System.GetUtcNow().AddHours(-1);
        using var browser = host.Browser();

        TestLog.Act("the browser goes through the sign-in");
        var callback = await BffTestHost.SignInAsync(browser);

        TestLog.Assert("refused, naming why: no session; a warning naming the sign-in that was not made anew");
        callback.Headers.Location!.OriginalString.Should().Be($"/?{BffEndpoints.SignInErrorParameter}={BffEndpoints.SignInFailed}");
        browser.SessionSecret.Should().BeNull();
        host.Services.GetFakeLogCollector().GetSnapshot().Should().Contain(record =>
            record.Id.Name == nameof(BffLog.SignInRefused) && record.Message.Contains("login_required"));
    }

    [Test]
    public async Task AnAppThatDoesNotSignInAnew_ShouldAskNoPrompt_AndTakeASignInTheProviderHeld()
    {
        TestLog.Arrange("a provider answering with a sign-in it made an hour ago");
        _host.Identity.SignedInAt = TimeProvider.System.GetUtcNow().AddHours(-1);
        using var browser = _host.Browser();

        TestLog.Act("the browser goes through the sign-in");
        var callback = await BffTestHost.SignInAsync(browser);

        TestLog.Assert("no prompt asked; the app's root, and the session");
        _host.Identity.AuthorizationPrompts.Should().Equal(string.Empty);
        callback.Headers.Location!.OriginalString.Should().Be("/");
        (await _host.SessionOfAsync(browser)).Should().NotBeNull();
    }

    // A sign-in the provider refused came back to /login, which went straight to the provider again: for an account the
    // app refuses (an admin app, an account without the admin's rights) the browser went round until it gave up.
    [TestCase("access_denied", BffEndpoints.SignInDenied)]
    [TestCase("server_error", BffEndpoints.SignInFailed)]
    public async Task ARefusedSignIn_ShouldLeadToTheAppNamingWhy_NotBackToTheSignIn(string error, string code)
    {
        TestLog.Arrange($"an identity provider answering the authorization with {error}");
        _host.Identity.AuthorizationError = error;
        using var browser = _host.Browser();

        TestLog.Act("the browser goes through the sign-in");
        var callback = await BffTestHost.SignInAsync(browser);

        TestLog.Assert("the app's root with the code, no session; a warning naming the provider's error");
        callback.StatusCode.Should().Be(HttpStatusCode.Redirect, await callback.Content.ReadAsStringAsync());
        callback.Headers.Location!.OriginalString.Should().Be($"/?{BffEndpoints.SignInErrorParameter}={code}");
        browser.SessionSecret.Should().BeNull();
        _host.Services.GetFakeLogCollector().GetSnapshot().Should().Contain(record =>
            record.Id.Name == nameof(BffLog.SignInRefused) && record.Level == LogLevel.Warning && record.Message.Contains(error));
    }

    [Test]
    public async Task ASessionWhoseRefreshTheProviderRefuses_ShouldEnd()
    {
        TestLog.Arrange("a session whose access token is already due, and an identity provider refusing its refresh token");
        _host.Identity.AccessTokenLifetime = TimeSpan.FromSeconds(1);
        using var browser = _host.Browser();
        await BffTestHost.SignInAsync(browser);
        // Kept apart: the answer clears the browser's cookie, and the store is asked by the secret itself.
        var secret = browser.SessionSecret!;
        var session = await _host.SessionOfAsync(secret);
        _host.Identity.RejectRefreshTokens = true;

        TestLog.Act("the browser calls the API");
        var response = await browser.GetApiAsync("api/echo");

        TestLog.Assert("401, the session gone and the cookie cleared; one line saying the session ended");
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await _host.SessionOfAsync(secret)).Should().BeNull();
        ShouldClearTheSessionCookie(response);
        Lines(nameof(BffLog.SessionClosed), session!.SessionId).Should().ContainSingle()
            .Which.Level.Should().Be(LogLevel.Information);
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
        await callback.ShouldBeProblemAsync(HttpStatusCode.BadGateway, "General.UpstreamFailure");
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
        await response.ShouldBeProblemAsync(HttpStatusCode.BadGateway, "General.UpstreamFailure");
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

    [Test]
    public async Task ACallWhoseTokenIsDue_ShouldRefreshItFirst_AndKeepTheRotatedTokens()
    {
        TestLog.Arrange("a session whose access token is due");
        _host.Identity.AccessTokenLifetime = TimeSpan.FromSeconds(1);
        using var browser = _host.Browser();
        await BffTestHost.SignInAsync(browser);
        _host.Identity.AccessTokenLifetime = TimeSpan.FromHours(1);

        TestLog.Act("the browser calls the API");
        var response = await browser.GetApiAsync("api/echo");

        TestLog.Assert("refreshed with the session's refresh token; the service got the new token; the rotated tokens are stored");
        (await response.Content.ReadAsStringAsync()).Should().Be($"Bearer {FakeIdentityServer.RefreshedAccessToken}");
        _host.Identity.RefreshRequests.Should().Equal(FakeIdentityServer.SignedInRefreshToken);
        var session = await _host.SessionOfAsync(browser);
        session!.AccessToken.Should().Be(FakeIdentityServer.RefreshedAccessToken);
        session.RefreshToken.Should().Be(FakeIdentityServer.RotatedRefreshToken);
    }

    [Test]
    public async Task AnUnknownCookie_ShouldBeUnauthorized()
    {
        using var browser = _host.Browser(SessionSecret.Create());

        var response = await browser.GetApiAsync("api/echo");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Test]
    public async Task ASession_ShouldHaveAnIdOfItsOwn_AndKeepTheCookiesSecretNowhere()
    {
        using var browser = _host.Browser();
        await BffTestHost.SignInAsync(browser);

        var session = await _host.SessionOfAsync(browser);

        Guid.Parse(session!.SessionId).Version.Should().Be(7);
        JsonSerializer.Serialize(session).Should().NotContain(browser.SessionSecret);
    }

    // A browser drops a SameSite=None cookie that is not Secure, so over plain http the sign-in could never come back
    // (ID2129), and it sends no Secure cookie over plain http at all; a test client keeps and sends either — so the
    // attributes are what is checked.
    [Test]
    public async Task ASignInOverALocalHttpAddress_ShouldSetCookiesABrowserKeepsAndSendsBack()
    {
        using var starting = _host.Browser();
        var login = await starting.Client.GetAsync(new Uri("login", UriKind.Relative));
        using var browser = _host.Browser();
        var callback = await BffTestHost.SignInAsync(browser);

        BffTestHost.AttributesOf(BffTestHost.StateCookie(login)).Should().Contain("samesite=lax").And.NotContain("secure");
        BffTestHost.AttributesOf(BffTestHost.SetCookie(callback, _host.App.SessionCookieName))
            .Should().Contain(["httponly", "samesite=strict", "path=/"]).And.NotContain("secure");
    }

    // The names a deployment's Redis already holds: a BFF moved onto this package keeps its sessions and its key ring.
    [Test]
    public async Task TheSessionsAndTheKeyRing_ShouldLiveInRedis_UnderTheApplicationsName()
    {
        using var browser = _host.Browser();
        await BffTestHost.SignInAsync(browser);
        var session = await _host.SessionOfAsync(browser);

        var redis = _host.Services.GetRequiredService<IConnectionMultiplexer>().GetDatabase();

        (await redis.KeyExistsAsync($"{_host.App.Name}:sessions:{session!.StoreKey}")).Should().BeTrue();
        var keys = await redis.ListRangeAsync($"{_host.App.Name}:data-protection:keys");
        keys.Should().NotBeEmpty().And.OnlyContain(key => key.ToString().StartsWith("<key ", StringComparison.Ordinal));
    }

    [Test]
    public void TheIdentityProvidersClient_ShouldHoldItsKeysInMemory_WithNoCertificate()
    {
        var client = _host.Services.GetRequiredService<IOptionsMonitor<OpenIddictClientOptions>>().CurrentValue;

        client.EncryptionCredentials.Should().NotBeEmpty().And.OnlyContain(credentials => credentials.Key is RsaSecurityKey);
        client.SigningCredentials.Should().NotBeEmpty().And.OnlyContain(credentials => credentials.Key is RsaSecurityKey);
    }

    [Test]
    public async Task Ready_ShouldCheckTheSessionStore()
    {
        using var browser = _host.Browser();

        var response = await browser.Client.GetAsync(new Uri("ready", UriKind.Relative));

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        var report = await response.Content.ReadFromJsonAsync<ReadinessReport>(PlatformJson.CreateDefault());
        report!.Checks.Should().Equal(new ReadinessCheck(RedisReadinessCheck.Name, HealthStatus.Healthy));
    }

    [Test]
    public async Task SigningInAndOut_ShouldWriteALineEach_NamingTheSession_NeverItsSecret()
    {
        TestLog.Arrange("a browser of a known account that has signed in");
        _host.Identity.Subject = GuidV7.NewGuid().ToString();
        using var browser = _host.Browser();
        await BffTestHost.SignInAsync(browser);
        var secret = browser.SessionSecret!;
        var session = await _host.SessionOfAsync(secret);

        TestLog.Act("the browser signs out");
        (await browser.Client.PostAsync(new Uri("logout", UriKind.Relative), content: null)).StatusCode.Should().Be(HttpStatusCode.Redirect);

        TestLog.Assert("one line each, the account on the sign-in; the cookie's secret in no line");
        var signedIn = Lines(nameof(BffLog.SignedIn), session!.SessionId).Should().ContainSingle().Subject;
        signedIn.Level.Should().Be(LogLevel.Information);
        signedIn.StructuredState.Should().Contain(new KeyValuePair<string, string?>("UserId", _host.Identity.Subject));
        Lines(nameof(BffLog.SignedOut), session.SessionId).Should().ContainSingle();
        _host.Services.GetFakeLogCollector().GetSnapshot().Should().NotContain(record => record.Message.Contains(secret));
    }

    [Test]
    public async Task ASignInStartedOnOneInstance_ShouldCompleteOnAnother()
    {
        TestLog.Arrange("a second instance on the same Redis and public address, its identity provider client with keys of its own");
        await using var second = await BffTestHost.StartAsync(new BffTestHostOptions
        {
            Identity = _host.Identity,
            Settings = new Dictionary<string, string?>
            {
                ["Bff:RedirectUri"] = _host.RedirectUri.AbsoluteUri,
                ["Bff:PostLogoutRedirectUri"] = new Uri(_host.RedirectUri, "signout-callback-oidc").AbsoluteUri
            }
        });
        using var onFirst = _host.Browser();
        using var identityPage = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false });
        using var onSecond = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false, UseProxy = false })
        {
            BaseAddress = second.Address
        };

        TestLog.Act("the browser starts the sign-in on the first instance and comes back to the second, with its cookies");
        var login = await onFirst.Client.GetAsync(new Uri("login", UriKind.Relative));
        var authorized = await identityPage.GetAsync(login.Headers.Location);
        var publicAddress = authorized.Headers.Location!;
        using var callback = new HttpRequestMessage(HttpMethod.Get, new Uri(publicAddress.PathAndQuery, UriKind.Relative));
        // Both instances stand behind one public address: the request names its host, whichever instance takes it.
        callback.Headers.Host = publicAddress.Authority;
        callback.Headers.Add("Cookie", BffTestHost.CookiesOf(login));
        var response = await onSecond.SendAsync(callback);

        TestLog.Assert("the second instance completes it: the state reads, a session opens, its cookie is set");
        response.StatusCode.Should().Be(HttpStatusCode.Redirect, ErrorsOf(second));
        BffTestHost.SetCookie(response, _host.App.SessionCookieName).Should().NotBeNullOrEmpty();
    }

    // What a host logged at Error, for a failure's message.
    private static string ErrorsOf(BffTestHost host) => string.Join(Environment.NewLine, host.Services.GetFakeLogCollector()
        .GetSnapshot().Where(record => record.Level >= LogLevel.Error).Select(record => $"{record.Message} {record.Exception}"));

    private List<FakeLogRecord> Lines(string name, string sessionId) =>
        [.. _host.Services.GetFakeLogCollector().GetSnapshot().Where(record => record.Id.Name == name
            && record.StructuredState != null
            && record.StructuredState.Contains(new KeyValuePair<string, string?>("SessionId", sessionId)))];

    private void ShouldGoToEndTheSignIn(HttpResponseMessage response)
    {
        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        response.Headers.Location!.GetLeftPart(UriPartial.Path)
            .Should().Be(new Uri(_host.Identity.BaseAddress, "connect/endsession").AbsoluteUri);
    }

    private void ShouldClearTheSessionCookie(HttpResponseMessage response) =>
        response.Headers.GetValues("Set-Cookie").Should()
            .Contain(cookie => cookie.StartsWith($"{_host.App.SessionCookieName}=;", StringComparison.Ordinal));

    private static DateTimeOffset WholeSeconds(DateTimeOffset instant) =>
        DateTimeOffset.FromUnixTimeSeconds(instant.ToUnixTimeSeconds());
}
