using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OpenIddict.Abstractions;
using OpenIddict.Client.AspNetCore;
using Platform.Shared.Kernel.Abstractions;
using Platform.Shared.Kernel.Primitives;
using Platform.Shared.Security;
using Platform.Shared.Web;

namespace Platform.Shared.Bff;

/// <summary>
/// The sign-in endpoints of a BFF: <c>/login</c> (the challenge), <c>/signin-oidc</c> (the identity provider's return:
/// the tokens go to a new session in Redis, its secret to the HttpOnly session cookie; a refused sign-in leads to the
/// app's root naming why), <c>/logout</c> (the session deleted, the cookie cleared, the refresh token revoked, the
/// provider's own sign-in ended) and <c>/signout-callback-oidc</c> (the provider's return from that).
/// </summary>
public static class BffEndpoints
{
    /// <summary>
    /// The query parameter of the app's root that names why a sign-in did not complete — one of
    /// <see cref="SignInDenied"/> and <see cref="SignInFailed"/>, which the app shows in its own words.
    /// </summary>
    public const string SignInErrorParameter = "signInError";

    /// <summary>The identity provider refused the sign-in: the account may not use this app (<c>access_denied</c>).</summary>
    public const string SignInDenied = "Bff.SignInDenied";

    /// <summary>The sign-in did not complete for any other reason.</summary>
    public const string SignInFailed = "Bff.SignInFailed";

    /// <summary>
    /// The query parameter of the app's root that says a sign-out did not end everything: <see cref="SignOutIncomplete"/>.
    /// </summary>
    public const string SignOutErrorParameter = "signOutError";

    /// <summary>
    /// Signed out of the app, but the identity provider could not be reached to end its own sign-in: the app tells the
    /// user to sign out again later or to close the browser.
    /// </summary>
    public const string SignOutIncomplete = "Bff.SignOutIncomplete";

    /// <summary>Where the identity provider sends the browser back with a sign-in's answer (<see cref="BffOptions.RedirectUri"/>).</summary>
    public const string SignInCallbackPath = "/signin-oidc";

    /// <summary>
    /// Where the identity provider sends the browser back once it has ended its own sign-in
    /// (<see cref="BffOptions.PostLogoutRedirectUri"/>).
    /// </summary>
    public const string SignOutCallbackPath = "/signout-callback-oidc";

    // The app's root: where a sign-in, a sign-out and a refused sign-in all lead.
    private const string AppRoot = "/";

    // The sign-in's state item naming when an application that signs in anew each time started it, in seconds.
    private const string SignInStartedItem = ".platform.sign-in-started";

    /// <summary>
    /// Maps the sign-in's routes — the browser's navigations, each answered by a redirect, which is what the API document
    /// says of them.
    /// </summary>
    public static IEndpointRouteBuilder MapPlatformBffSignIn(this IEndpointRouteBuilder app)
    {
        app.MapGet("/login", Login).AsANavigation(
            "SignIn", "Start a sign-in",
            "Leads the browser to the identity provider's sign-in, which returns it to the sign-in's callback.");
        app.MapGet(SignInCallbackPath, SignInOidc).AsANavigation(
            "CompleteSignIn", "Complete a sign-in",
            "The identity provider's return: the session made and its cookie set, then the app; a sign-in refused leads " +
            "to the app with `signInError`.");
        app.MapPost("/logout", Logout).AsANavigation(
            "SignOut", "End the session and the sign-in",
            "Ends the session, revokes its refresh token and leads the browser to the identity provider's sign-out, which " +
            "returns it to the sign-out's callback; to the app with `signOutError` when the provider cannot be reached.");

        // As a delegate, not a request delegate: the same handler, answering by itself, but described like the others.
        app.MapGet(SignOutCallbackPath, (Delegate)SignedOut).AsANavigation(
            "CompleteSignOut", "Complete a sign-out", "The identity provider's return once its own sign-in ended: the app.");

        return app;
    }

    // A browser's navigation of the sign-in: anyone's, answered by a redirect, named and described in the API document.
    private static RouteHandlerBuilder AsANavigation(
        this RouteHandlerBuilder route, string name, string summary, string description) =>
        route.AllowAnonymous()
            .Produces(StatusCodes.Status302Found)
            .WithName(name)
            .WithSummary(summary)
            .WithDescription(description)
            .WithTags(PlatformApiTags.SignIn);

    /// <summary>
    /// Starts the Authorization Code + PKCE flow: the OpenIddict client's challenge sends the browser to the identity
    /// provider's authorize endpoint — for an application that signs in anew each time, asking for a sign-in made anew and
    /// keeping when it asked in the sign-in's state, which the client protects and gives back at its return.
    /// </summary>
    private static IResult Login(BffApplication application, TimeProvider clock)
    {
        var properties = new AuthenticationProperties { RedirectUri = AppRoot };
        if (application.SignsInAnewEachTime)
        {
            properties.Parameters[OpenIddictConstants.Parameters.Prompt] = OpenIddictConstants.PromptValues.Login;
            properties.SetString(SignInStartedItem, clock.GetUtcNow().ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture));
        }

        return Results.Challenge(properties, [OpenIddictClientAspNetCoreDefaults.AuthenticationScheme]);
    }

    /// <summary>
    /// Whether the identity token says the sign-in was made after this one started (<c>auth_time</c>), give or take the
    /// platform's clock skew; a token that does not say is no such sign-in.
    /// </summary>
    private static bool SignedInAnew(AuthenticateResult result) =>
        long.TryParse(result.Properties?.GetString(SignInStartedItem), NumberStyles.None, CultureInfo.InvariantCulture, out var started)
        && long.TryParse(result.Principal?.FindFirstValue(OpenIddictConstants.Claims.AuthenticationTime), NumberStyles.None, CultureInfo.InvariantCulture, out var signedIn)
        && DateTimeOffset.FromUnixTimeSeconds(signedIn) >= DateTimeOffset.FromUnixTimeSeconds(started) - PlatformAuthOptions.ClockSkew;

    /// <summary>
    /// The identity provider's return. OpenIddict has validated the response and exchanged the code; the tokens are kept
    /// in a new session in Redis under the hash of a new random secret, and the secret becomes the session cookie. A
    /// sign-in the provider refused, or one that did not complete, leads to the app's root naming why — never back to
    /// <c>/login</c>, which would go straight to the provider again.
    /// </summary>
    private static async Task<IResult> SignInOidc(
        HttpContext httpContext,
        ISessionStore sessionStore,
        BffApplication application,
        IOptions<BffOptions> settings,
        TimeProvider clock,
        ILoggerFactory loggerFactory,
        CancellationToken ct)
    {
        var logger = loggerFactory.CreateLogger(typeof(BffEndpoints));
        if (httpContext.GetOpenIddictClientResponse()?.Error is { } error)
        {
            return Refused(logger, error);
        }

        var result = await httpContext.AuthenticateAsync(OpenIddictClientAspNetCoreDefaults.AuthenticationScheme);
        if (result?.Principal is not { Identity.IsAuthenticated: true })
        {
            return Refused(logger, result?.Failure?.Message ?? OpenIddictConstants.Errors.InvalidRequest);
        }

        // The provider was asked for a sign-in made anew: one made before is not the person's step at this sign-in.
        if (application.SignsInAnewEachTime && !SignedInAnew(result))
        {
            return Refused(logger, OpenIddictConstants.Errors.LoginRequired);
        }

        var tokens = result.Properties?.GetTokens().ToList() ?? [];
        var accessToken = tokens.FirstOrDefault(t => t.Name == OpenIddictClientAspNetCoreConstants.Tokens.BackchannelAccessToken)?.Value;
        var refreshToken = tokens.FirstOrDefault(t => t.Name == OpenIddictClientAspNetCoreConstants.Tokens.RefreshToken)?.Value;
        if (accessToken is null || refreshToken is null)
        {
            return Refused(logger, OpenIddictConstants.Errors.MissingToken);
        }

        var userId = TokenSubject.Of(result.Principal) ?? string.Empty;

        var secret = SessionSecret.Create();
        var session = new BffSession
        {
            SessionId = GuidV7.NewGuid().ToString("N"),
            StoreKey = SessionSecret.StoreKeyOf(secret),
            AccessToken = accessToken,
            RefreshToken = refreshToken,
            AccessTokenExpiresAtUtc = AccessTokenExpiry.Of(accessToken, ResponseExpiry(tokens)),
            UserId = userId,
            SignedInAtUtc = clock.GetUtcNow()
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

        BffLog.SignedIn(logger, session.UserId, session.SessionId);
        return Results.Redirect(AppRoot);
    }

    /// <summary>A sign-in that did not complete: a warning naming the provider's error code, and the app's root naming why.</summary>
    private static IResult Refused(ILogger logger, string error)
    {
        BffLog.SignInRefused(logger, error);
        var code = error == OpenIddictConstants.Errors.AccessDenied ? SignInDenied : SignInFailed;
        return Results.Redirect($"{AppRoot}?{SignInErrorParameter}={code}");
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
    /// Sign-out, a navigation of the browser (a form's POST): the session deleted and the cookie cleared, the refresh
    /// token revoked at the identity provider, then the browser sent to the provider to end its own sign-in too (OpenID
    /// Connect RP-Initiated Logout) — its sign-in cookie would otherwise let "sign in" in the same browser through without
    /// the password. The session goes first, so the user is signed out here even when the provider cannot be reached; the
    /// revocation is best effort. Without a session the provider's sign-in is ended all the same.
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
        var session = secret is null ? null : await sessionStore.GetAsync(SessionSecret.StoreKeyOf(secret), ct);
        if (session is not null)
        {
            await sessionStore.DeleteAsync(session, ct);
            var logger = loggerFactory.CreateLogger(typeof(BffEndpoints));
            BffLog.SignedOut(logger, session.SessionId);
            await tokenService.RevokeAsync(session, ct);
        }

        if (!await tokenService.CanReachProviderAsync(ct))
        {
            return Results.Redirect($"{AppRoot}?{SignOutErrorParameter}={SignOutIncomplete}");
        }

        return Results.SignOut(
            new AuthenticationProperties { RedirectUri = AppRoot },
            [OpenIddictClientAspNetCoreDefaults.AuthenticationScheme]);
    }

    /// <summary>
    /// The identity provider's return once it has ended its sign-in: OpenIddict checks the state the sign-out sent, and the
    /// browser goes to the app. It answers by itself (one returning a result would be dropped).
    /// </summary>
    private static async Task SignedOut(HttpContext httpContext)
    {
        var result = await httpContext.AuthenticateAsync(OpenIddictClientAspNetCoreDefaults.AuthenticationScheme);
        httpContext.Response.Redirect(result.Properties?.RedirectUri ?? AppRoot);
    }
}
