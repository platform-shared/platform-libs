using System.Net;
using System.Text.Json;
using FluentAssertions;
using NUnit.Framework;
using Platform.Shared.Testing;

namespace Platform.Shared.IntegrationTests.Bff;

/// <summary>
/// A BFF whose public address is https, behind the edge proxy it trusts, which takes TLS off: the sign-in runs only over
/// what the browser reached as https, and its cookies are <c>Secure</c>.
/// </summary>
[TestFixture]
public sealed class BffEdgeTests
{
    private BffTestHost _host = null!;

    [OneTimeSetUp]
    public async Task StartAsync() =>
        _host = await BffTestHost.StartAsync(new BffTestHostOptions { PublicScheme = Uri.UriSchemeHttps });

    [OneTimeTearDown]
    public async Task StopAsync() => await _host.DisposeAsync();

    [SetUp]
    public void ResetIdentityProvider() => _host.Identity.Reset();

    // The identity provider's client throws here: an https deployment reached over plain http is a misconfiguration (an
    // edge proxy the BFF does not trust), so it is the deployment's error — a 500 the operator sees, not a browser's 4xx.
    [Test]
    public async Task ASignInReachingTheHttpsAddressOverPlainHttp_ShouldNotStart()
    {
        using var browser = _host.Browser();

        var response = await browser.Client.GetAsync(new Uri("login", UriKind.Relative));

        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError, await response.Content.ReadAsStringAsync());
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("errorCode").GetString()
            .Should().Be("General.Internal");
        response.Headers.Location.Should().BeNull("the browser is not sent on to the identity provider");
    }

    [Test]
    public async Task ASignInTheEdgeForwardsAsHttps_ShouldStart_WithASecureStateCookieABrowserKeeps()
    {
        using var edge = _host.EdgeClient();

        var login = await edge.GetAsync(new Uri("login", UriKind.Relative));

        login.StatusCode.Should().Be(HttpStatusCode.Redirect, await login.Content.ReadAsStringAsync());
        login.Headers.Location!.AbsoluteUri.Should().StartWith(new Uri(_host.Identity.BaseAddress, "connect/authorize").AbsoluteUri);
        BffTestHost.AttributesOf(BffTestHost.StateCookie(login)).Should().Contain(["samesite=lax", "secure"]);
    }

    [Test]
    public async Task OnAnHttpsAddress_TheSessionCookie_ShouldBeSecure()
    {
        TestLog.Act("a browser goes through the whole sign-in behind the edge");
        var callback = await _host.SignInBehindTheEdgeAsync();

        TestLog.Assert("signed in; the session cookie is Secure, HttpOnly and Strict");
        callback.StatusCode.Should().Be(HttpStatusCode.Redirect, await callback.Content.ReadAsStringAsync());
        BffTestHost.AttributesOf(BffTestHost.SetCookie(callback, _host.App.SessionCookieName))
            .Should().Contain(["secure", "httponly", "samesite=strict"]);
    }
}
