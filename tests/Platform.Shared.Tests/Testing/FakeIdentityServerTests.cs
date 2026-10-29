using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using NUnit.Framework;
using Platform.Shared.Testing;

namespace Platform.Shared.Tests.Testing;

/// <summary>
/// The OpenID Connect authority stand-in speaks the protocol a client relies on: discovery names its own endpoints
/// and key set, the token endpoint answers a refresh grant or rejects it, revocation is recorded.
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

    private Task<HttpResponseMessage> RefreshAsync(string refreshToken)
        => _client.PostAsync("connect/token", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = refreshToken
        }));
}
