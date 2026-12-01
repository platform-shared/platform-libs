using System.Buffers.Text;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Platform.Shared.Testing;

/// <summary>
/// A stand-in for an identity provider as the OpenID Connect authority of a BFF, on a real port, speaking just enough
/// of the protocol for an OpenIddict client — discovery, the key set, the authorization code flow with a signed
/// identity token, the refresh grant, revocation and the end of a sign-in (RP-Initiated Logout). A protocol client is
/// tested against a protocol-level stand-in, not a fake of its own wrapper: the client's real configuration then meets a
/// real exchange. Tests choose how the authorization and token endpoints answer and read what reached them. It plays the authority only; the identity provider as a proxied
/// downstream is a stand-in of its own.
/// </summary>
public sealed class FakeIdentityServer : IAsyncDisposable
{
    public const string SignedInAccessToken = "access-signed-in";
    public const string SignedInRefreshToken = "refresh-signed-in";
    public const string RefreshedAccessToken = "access-refreshed";
    public const string RotatedRefreshToken = "refresh-rotated";

    private const string SigningKeyId = "fake-identity";
    private const string DefaultSubject = "fake-subject";
    private static readonly TimeSpan DefaultAccessTokenLifetime = TimeSpan.FromHours(1);

    private readonly WebApplication _app;
    private readonly RSA _signingKey = RSA.Create(2048);
    private readonly ConcurrentDictionary<string, AuthorizationGrant> _grants = new();

    private FakeIdentityServer(WebApplication app) => _app = app;

    /// <summary>The server's base address, e.g. <c>http://127.0.0.1:51234/</c>.</summary>
    public Uri BaseAddress { get; private set; } = null!;

    /// <summary>The account that signs in at the authorization endpoint (the identity token's <c>sub</c>).</summary>
    public string Subject { get; set; } = DefaultSubject;

    /// <summary>How long the access tokens this server issues live (<c>expires_in</c>).</summary>
    public TimeSpan AccessTokenLifetime { get; set; } = DefaultAccessTokenLifetime;

    /// <summary>The access token a sign-in issues: opaque by default, a JWT for a client that reads its claims.</summary>
    public string AccessTokenAtSignIn { get; set; } = SignedInAccessToken;

    /// <summary>The access token a refresh issues: opaque by default, a JWT for a client that reads its claims.</summary>
    public string AccessTokenAtRefresh { get; set; } = RefreshedAccessToken;

    /// <summary>When true the token endpoint rejects every refresh token with <c>invalid_grant</c>.</summary>
    public bool RejectRefreshTokens { get; set; }

    /// <summary>When true the token endpoint's answers name no <c>expires_in</c> — the protocol recommends it, no more.</summary>
    public bool OmitExpiresIn { get; set; }

    /// <summary>
    /// The error the authorization endpoint answers with instead of a code (<c>access_denied</c>, say), or null to sign
    /// the account in.
    /// </summary>
    public string? AuthorizationError { get; set; }

    /// <summary>
    /// When the account signed in, as the identity token names it (<c>auth_time</c>): the moment of the authorization
    /// unless a test chooses another — a sign-in the provider held from before.
    /// </summary>
    public DateTimeOffset? SignedInAt { get; set; }

    /// <summary>The prompt each authorization request named, in their order (empty for none).</summary>
    public ConcurrentQueue<string> AuthorizationPrompts { get; } = new();

    /// <summary>
    /// When set, the token endpoint holds every refresh until it completes: a test does something meanwhile, then lets
    /// the refresh through by completing it.
    /// </summary>
    public TaskCompletionSource? RefreshGate { get; set; }

    /// <summary>The refresh tokens the client presented to the token endpoint.</summary>
    public ConcurrentQueue<string> RefreshRequests { get; } = new();

    /// <summary>The tokens the client revoked.</summary>
    public ConcurrentQueue<string> RevokedTokens { get; } = new();

    /// <summary>The requests that reached the end session endpoint, in their order.</summary>
    public ConcurrentQueue<EndSessionRequest> EndSessionRequests { get; } = new();

    public static async Task<FakeIdentityServer> StartAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");

        var app = builder.Build();
        var server = new FakeIdentityServer(app);
        server.MapEndpoints();

        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features
            .GetRequiredFeature<IServerAddressesFeature>().Addresses.Single();
        server.BaseAddress = new Uri(address + "/");
        return server;
    }

    /// <summary>Back to answering every refresh for the default account, with the default tokens and nothing recorded.</summary>
    public void Reset()
    {
        RejectRefreshTokens = false;
        OmitExpiresIn = false;
        AuthorizationError = null;
        SignedInAt = null;
        AuthorizationPrompts.Clear();
        RefreshGate = null;
        EndSessionRequests.Clear();
        Subject = DefaultSubject;
        AccessTokenLifetime = DefaultAccessTokenLifetime;
        AccessTokenAtSignIn = SignedInAccessToken;
        AccessTokenAtRefresh = RefreshedAccessToken;
        RefreshRequests.Clear();
        RevokedTokens.Clear();
        _grants.Clear();
    }

    public async ValueTask DisposeAsync()
    {
        await _app.DisposeAsync();
        _signingKey.Dispose();
    }

    private void MapEndpoints()
    {
        _app.MapGet("/.well-known/openid-configuration", () => Results.Json(new Dictionary<string, object>
        {
            ["issuer"] = BaseAddress.AbsoluteUri,
            ["authorization_endpoint"] = new Uri(BaseAddress, "connect/authorize").AbsoluteUri,
            ["token_endpoint"] = new Uri(BaseAddress, "connect/token").AbsoluteUri,
            ["revocation_endpoint"] = new Uri(BaseAddress, "connect/revoke").AbsoluteUri,
            ["end_session_endpoint"] = new Uri(BaseAddress, "connect/endsession").AbsoluteUri,
            ["jwks_uri"] = new Uri(BaseAddress, ".well-known/jwks").AbsoluteUri,
            ["grant_types_supported"] = new[] { "authorization_code", "refresh_token" },
            ["response_types_supported"] = new[] { "code" },
            ["response_modes_supported"] = new[] { "query", "form_post" },
            ["code_challenge_methods_supported"] = new[] { "S256" },
            ["token_endpoint_auth_methods_supported"] = new[] { "client_secret_basic", "client_secret_post" },
            ["revocation_endpoint_auth_methods_supported"] = new[] { "client_secret_basic", "client_secret_post" },
            ["subject_types_supported"] = new[] { "public" },
            ["id_token_signing_alg_values_supported"] = new[] { "RS256" }
        }));

        var key = _signingKey.ExportParameters(includePrivateParameters: false);
        var jwks = new
        {
            keys = new[]
            {
                new
                {
                    kty = "RSA",
                    use = "sig",
                    alg = "RS256",
                    kid = SigningKeyId,
                    n = Base64Url.EncodeToString(key.Modulus),
                    e = Base64Url.EncodeToString(key.Exponent)
                }
            }
        };
        _app.MapGet("/.well-known/jwks", () => Results.Json(jwks));

        // The account has already signed in: the code goes straight back to the client — or the error a test chose.
        _app.MapGet("/connect/authorize", (HttpRequest request) =>
        {
            var state = Uri.EscapeDataString(request.Query["state"].ToString());
            AuthorizationPrompts.Enqueue(request.Query["prompt"].ToString());
            if (AuthorizationError is { } error)
            {
                return Results.Redirect($"{request.Query["redirect_uri"]}?error={Uri.EscapeDataString(error)}&state={state}");
            }

            // A code is a secret, not a key: random bytes, as a real authority issues it.
            var code = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
            _grants[code] = new AuthorizationGrant(
                request.Query["client_id"].ToString(), request.Query["nonce"].ToString(), SignedInAt ?? TimeProvider.System.GetUtcNow());
            return Results.Redirect($"{request.Query["redirect_uri"]}?code={code}&state={state}");
        });

        _app.MapPost("/connect/token", async (HttpRequest request) =>
        {
            var form = await request.ReadFormAsync();
            if (form["grant_type"] == "authorization_code")
            {
                return ExchangeCode(form["code"].ToString());
            }

            var refreshToken = form["refresh_token"].ToString();
            RefreshRequests.Enqueue(refreshToken);
            if (RefreshGate is { } gate)
            {
                await gate.Task;
            }

            return Refresh();
        });

        // The sign-in ends here, and the browser goes back where the client asked, with its state.
        _app.MapGet("/connect/endsession", (HttpRequest request) =>
        {
            var ended = new EndSessionRequest(
                request.Query["client_id"].ToString(),
                request.Query["post_logout_redirect_uri"].ToString(),
                request.Query["state"].ToString());
            EndSessionRequests.Enqueue(ended);

            return string.IsNullOrEmpty(ended.PostLogoutRedirectUri)
                ? Results.Ok()
                : Results.Redirect($"{ended.PostLogoutRedirectUri}?state={Uri.EscapeDataString(ended.State)}");
        });

        _app.MapPost("/connect/revoke", async (HttpRequest request) =>
        {
            var form = await request.ReadFormAsync();
            RevokedTokens.Enqueue(form["token"].ToString());
            return Results.Ok();
        });
    }

    private IResult ExchangeCode(string code)
    {
        if (!_grants.TryRemove(code, out var grant))
        {
            return InvalidGrant("The authorization code is not valid.");
        }

        var response = TokenResponse(AccessTokenAtSignIn, SignedInRefreshToken);
        response["id_token"] = SignIdentityToken(grant);
        return Results.Json(response);
    }

    private IResult Refresh()
    {
        return RejectRefreshTokens
            ? InvalidGrant("The refresh token is no longer valid.")
            : Results.Json(TokenResponse(AccessTokenAtRefresh, RotatedRefreshToken));
    }

    private Dictionary<string, object> TokenResponse(string accessToken, string refreshToken)
    {
        var response = new Dictionary<string, object>
        {
            ["access_token"] = accessToken,
            ["token_type"] = "Bearer",
            ["refresh_token"] = refreshToken
        };

        if (!OmitExpiresIn)
        {
            response["expires_in"] = (long)AccessTokenLifetime.TotalSeconds;
        }

        return response;
    }

    private static IResult InvalidGrant(string description) => Results.Json(
        new { error = "invalid_grant", error_description = description },
        statusCode: StatusCodes.Status400BadRequest);

    private string SignIdentityToken(AuthorizationGrant grant)
    {
        // The real clock: the client under test checks the identity token's times against it.
        var now = TimeProvider.System.GetUtcNow();
        var header = Encode(new { alg = "RS256", typ = "JWT", kid = SigningKeyId });
        var payload = Encode(new
        {
            iss = BaseAddress.AbsoluteUri,
            sub = Subject,
            aud = grant.ClientId,
            iat = now.ToUnixTimeSeconds(),
            exp = now.AddMinutes(20).ToUnixTimeSeconds(),
            nonce = grant.Nonce,
            auth_time = grant.SignedInAt.ToUnixTimeSeconds()
        });

        var signature = _signingKey.SignData(
            Encoding.ASCII.GetBytes($"{header}.{payload}"), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return $"{header}.{payload}.{Base64Url.EncodeToString(signature)}";
    }

    private static string Encode<T>(T value) => Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(value));

    private sealed record AuthorizationGrant(string ClientId, string Nonce, DateTimeOffset SignedInAt);
}

/// <summary>A request to end a sign-in, as it reached the identity provider's end session endpoint.</summary>
public sealed record EndSessionRequest(string ClientId, string PostLogoutRedirectUri, string State);
