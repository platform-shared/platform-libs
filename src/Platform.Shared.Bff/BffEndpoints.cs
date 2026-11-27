using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OpenIddict.Abstractions;
using OpenIddict.Client.AspNetCore;
using Platform.Shared.Kernel.Primitives;

namespace Platform.Shared.Bff;

/// <summary>
/// The sign-in endpoints of a BFF: <c>/login</c> (the challenge), <c>/signin-oidc</c> (the identity provider's return:
/// the tokens go to a new session in Redis, its secret to the HttpOnly session cookie) and <c>/logout</c> (the session
/// deleted, the cookie cleared, the refresh token revoked).
/// </summary>
public static class BffEndpoints
{
    public static IEndpointRouteBuilder MapPlatformBffSignIn(this IEndpointRouteBuilder app)
    {
        app.MapGet("/login", Login).AllowAnonymous();
        app.MapGet("/signin-oidc", SignInOidc).AllowAnonymous();
        app.MapPost("/logout", Logout).AllowAnonymous();

        return app;
    }

    /// <summary>
    /// Starts the Authorization Code + PKCE flow: the OpenIddict client's challenge sends the browser to the identity
    /// provider's authorize endpoint.
    /// </summary>
    private static IResult Login() =>
        Results.Challenge(
            new AuthenticationProperties { RedirectUri = "/" },
            [OpenIddictClientAspNetCoreDefaults.AuthenticationScheme]);

    /// <summary>
    /// The identity provider's return. OpenIddict has validated the response and exchanged the code; the tokens are kept
    /// in a new session in Redis under the hash of a new random secret, and the secret becomes the session cookie.
    /// </summary>
    private static async Task<IResult> SignInOidc(
        HttpContext httpContext,
        ISessionStore sessionStore,
        BffApplication application,
        IOptions<BffOptions> settings,
        ILoggerFactory loggerFactory,
        CancellationToken ct)
    {
        var result = await httpContext.AuthenticateAsync(OpenIddictClientAspNetCoreDefaults.AuthenticationScheme);
        if (result?.Principal is not { Identity.IsAuthenticated: true })
        {
            return Results.Redirect("/login");
        }

        var tokens = result.Properties?.GetTokens().ToList() ?? [];
        var accessToken = tokens.FirstOrDefault(t => t.Name == OpenIddictClientAspNetCoreConstants.Tokens.BackchannelAccessToken)?.Value;
        var refreshToken = tokens.FirstOrDefault(t => t.Name == OpenIddictClientAspNetCoreConstants.Tokens.RefreshToken)?.Value;
        if (accessToken is null || refreshToken is null)
        {
            return Results.Redirect("/login");
        }

        var userId = result.Principal.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? result.Principal.FindFirstValue(OpenIddictConstants.Claims.Subject)
            ?? string.Empty;

        var secret = SessionSecret.Create();
        var session = new BffSession
        {
            SessionId = GuidV7.NewGuid().ToString("N"),
            StoreKey = SessionSecret.StoreKeyOf(secret),
            AccessToken = accessToken,
            RefreshToken = refreshToken,
            AccessTokenExpiresAtUtc = AccessTokenExpiry.Of(accessToken, ResponseExpiry(tokens)),
            UserId = userId
        };

        await sessionStore.SaveAsync(session, ct);

        httpContext.Response.Cookies.Append(
            application.SessionCookieName,
            secret,
            new CookieOptions
            {
                HttpOnly = true,
                // Secure whenever the BFF's public address is https; a local one over plain http cannot carry it.
                Secure = settings.Value.IsPublicAddressHttps,
                SameSite = SameSiteMode.Strict,
                Path = "/"
            });

        var logger = loggerFactory.CreateLogger(typeof(BffEndpoints));
        BffLog.SignedIn(logger, session.UserId, session.SessionId);
        return Results.Redirect("/");
    }

    /// <summary>
    /// The expiry of the exchange's access token as the token response named it (<c>expires_in</c>), or null. Not the
    /// ticket's <c>ExpiresUtc</c>: that is the expiry of OpenIddict's state token, 15 minutes from the challenge.
    /// </summary>
    private static DateTimeOffset? ResponseExpiry(List<AuthenticationToken> tokens)
    {
        var expiry = tokens
            .FirstOrDefault(t => t.Name == OpenIddictClientAspNetCoreConstants.Tokens.BackchannelAccessTokenExpirationDate)?.Value;

        return expiry is null
            ? null
            : DateTimeOffset.Parse(expiry, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
    }

    /// <summary>
    /// Sign-out: the session deleted and the cookie cleared, then the refresh token revoked at the identity provider.
    /// The session goes first, so the user is signed out here even when the identity provider cannot be reached; the
    /// revocation is best effort.
    /// </summary>
    private static async Task<IResult> Logout(
        HttpContext httpContext,
        ISessionStore sessionStore,
        ITokenService tokenService,
        BffApplication application,
        ILoggerFactory loggerFactory,
        CancellationToken ct)
    {
        var secret = httpContext.Request.Cookies[application.SessionCookieName];
        httpContext.Response.Cookies.Delete(application.SessionCookieName);
        if (secret is null)
        {
            return Results.Ok();
        }

        var storeKey = SessionSecret.StoreKeyOf(secret);
        var session = await sessionStore.GetAsync(storeKey, ct);
        await sessionStore.DeleteAsync(storeKey, ct);
        if (session is not null)
        {
            var logger = loggerFactory.CreateLogger(typeof(BffEndpoints));
            BffLog.SignedOut(logger, session.SessionId);
            await tokenService.RevokeAsync(session, ct);
        }

        return Results.Ok();
    }
}
