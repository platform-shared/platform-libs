using System.Buffers.Text;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.WebUtilities;
using NUnit.Framework;
using Platform.Shared.Testing;

namespace Platform.Shared.Tests.Testing;

/// <summary>
/// The OpenID Connect authority stand-in speaks the protocol a client relies on: discovery names its own endpoints
/// and key set, the code flow issues a signed identity token, the token endpoint answers a refresh grant or rejects
/// it, revocation is recorded. That a real OpenIddict client accepts it is proven by the BFFs' sign-in tests.
/// </summary>
[TestFixture]
public class FakeIdentityServerTests
{
    private FakeIdentityServer _server = null!;
    private HttpClient _client = null!;

    [OneTimeSetUp]
    public async Task OneTimeSetUp()
    {
        _server = await FakeIdentityServer.StartAsync();
        _client = new HttpClient { BaseAddress = _server.BaseAddress };
    }

    [OneTimeTearDown]
    public async Task OneTimeTearDown()
    {
        _client?.Dispose();
        if (_server is not null)
        {
            await _server.DisposeAsync();
        }
    }

    [SetUp]
    public void SetUp() => _server.Reset();

    [Test]
    public async Task Discovery_ShouldNameItsOwnEndpoints_AndAKeySet()
    {
        var discovery = await _client.GetFromJsonAsync<JsonElement>(".well-known/openid-configuration");
        var keys = await _client.GetFromJsonAsync<JsonElement>(".well-known/jwks");

        discovery.GetProperty("issuer").GetString().Should().Be(_server.BaseAddress.AbsoluteUri);
        discovery.GetProperty("token_endpoint").GetString().Should().Be(new Uri(_server.BaseAddress, "connect/token").AbsoluteUri);
        keys.GetProperty("keys").GetArrayLength().Should().Be(1);
    }

    [Test]
    public async Task TokenEndpoint_ShouldRefresh_OrReject_AndRevocationShouldBeRecorded()
    {
        TestLog.Act("refresh, then refresh while refreshes are rejected, then revoke");
        var refreshed = await RefreshAsync("refresh-1");
        _server.RejectRefreshTokens = true;
        var rejected = await RefreshAsync("refresh-2");
        var revoked = await _client.PostAsync("connect/revoke", new FormUrlEncodedContent(new Dictionary<string, string> { ["token"] = "refresh-1" }));

        TestLog.Assert("new tokens, then invalid_grant; every token presented and revoked is recorded");
        refreshed.StatusCode.Should().Be(HttpStatusCode.OK);
        (await refreshed.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("access_token").GetString()
            .Should().Be(FakeIdentityServer.RefreshedAccessToken);
        rejected.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await rejected.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString().Should().Be("invalid_grant");
        revoked.StatusCode.Should().Be(HttpStatusCode.OK);
        _server.RefreshRequests.Should().Equal("refresh-1", "refresh-2");
        _server.RevokedTokens.Should().Equal("refresh-1");
    }

    [Test]
    public async Task CodeFlow_ShouldIssueTheTokens_WithAnIdentityTokenSignedByItsKeySet_OnlyOnce()
    {
        TestLog.Arrange("an account and an access token lifetime the test chooses");
        _server.Subject = "the-account";
        _server.AccessTokenLifetime = TimeSpan.FromMinutes(5);
        using var browser = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = _server.BaseAddress };

        TestLog.Act("authorize, then exchange the code twice");
        var authorized = await browser.GetAsync("connect/authorize?client_id=the-client&nonce=the-nonce&state=a%20state&redirect_uri=https://app.test/callback");
        var query = QueryHelpers.ParseQuery(authorized.Headers.Location!.Query);
        var exchanged = await ExchangeAsync(query["code"].ToString());
        var repeated = await ExchangeAsync(query["code"].ToString());

        TestLog.Assert("back to the client with the state; the tokens and their lifetime; the code does not work twice");
        authorized.Headers.Location!.GetLeftPart(UriPartial.Path).Should().Be("https://app.test/callback");
        query["state"].ToString().Should().Be("a state");
        exchanged.StatusCode.Should().Be(HttpStatusCode.OK);
        var tokens = await exchanged.Content.ReadFromJsonAsync<JsonElement>();
        tokens.GetProperty("access_token").GetString().Should().Be(FakeIdentityServer.SignedInAccessToken);
        tokens.GetProperty("refresh_token").GetString().Should().Be(FakeIdentityServer.SignedInRefreshToken);
        tokens.GetProperty("expires_in").GetInt64().Should().Be(300);
        var claims = await ReadVerifiedClaimsAsync(tokens.GetProperty("id_token").GetString()!);
        claims.GetProperty("iss").GetString().Should().Be(_server.BaseAddress.AbsoluteUri);
        claims.GetProperty("sub").GetString().Should().Be("the-account");
        claims.GetProperty("aud").GetString().Should().Be("the-client");
        claims.GetProperty("nonce").GetString().Should().Be("the-nonce");
        repeated.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await repeated.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString().Should().Be("invalid_grant");
    }

    [Test]
    public async Task TheAccessTokens_ShouldBeTheOnesTheTestChose_UntilAReset()
    {
        TestLog.Arrange("a test that chooses both access tokens");
        _server.AccessTokenAtSignIn = "token-of-the-sign-in";
        _server.AccessTokenAtRefresh = "token-of-the-refresh";

        TestLog.Act("sign in and refresh, then the same after a reset");
        var signedIn = await AccessTokenOfAsync(await SignInAsync());
        var refreshed = await AccessTokenOfAsync(await RefreshAsync("refresh-1"));
        _server.Reset();
        var signedInByDefault = await AccessTokenOfAsync(await SignInAsync());
        var refreshedByDefault = await AccessTokenOfAsync(await RefreshAsync("refresh-2"));

        TestLog.Assert("the chosen tokens, then the defaults");
        signedIn.Should().Be("token-of-the-sign-in");
        refreshed.Should().Be("token-of-the-refresh");
        signedInByDefault.Should().Be(FakeIdentityServer.SignedInAccessToken);
        refreshedByDefault.Should().Be(FakeIdentityServer.RefreshedAccessToken);
    }

    private async Task<HttpResponseMessage> SignInAsync()
    {
        using var browser = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = _server.BaseAddress };
        var authorized = await browser.GetAsync("connect/authorize?client_id=the-client&nonce=the-nonce&state=a-state&redirect_uri=https://app.test/callback");
        return await ExchangeAsync(QueryHelpers.ParseQuery(authorized.Headers.Location!.Query)["code"].ToString());
    }

    private static async Task<string> AccessTokenOfAsync(HttpResponseMessage response)
        => (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("access_token").GetString()!;

    private Task<HttpResponseMessage> ExchangeAsync(string code)
        => _client.PostAsync("connect/token", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code
        }));

    private async Task<JsonElement> ReadVerifiedClaimsAsync(string token)
    {
        var parts = token.Split('.');
        var key = (await _client.GetFromJsonAsync<JsonElement>(".well-known/jwks")).GetProperty("keys")[0];
        using var rsa = RSA.Create(new RSAParameters
        {
            Modulus = Base64Url.DecodeFromChars(key.GetProperty("n").GetString()),
            Exponent = Base64Url.DecodeFromChars(key.GetProperty("e").GetString())
        });

        rsa.VerifyData(
                Encoding.ASCII.GetBytes($"{parts[0]}.{parts[1]}"), Base64Url.DecodeFromChars(parts[2]),
                HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
            .Should().BeTrue("the token is signed by the key the key set publishes");
        return JsonSerializer.Deserialize<JsonElement>(Base64Url.DecodeFromChars(parts[1]));
    }

    private Task<HttpResponseMessage> RefreshAsync(string refreshToken)
        => _client.PostAsync("connect/token", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = refreshToken
        }));
}
