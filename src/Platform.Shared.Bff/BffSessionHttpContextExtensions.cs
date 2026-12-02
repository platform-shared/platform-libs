using Microsoft.AspNetCore.Http;

namespace Platform.Shared.Bff;

/// <summary>
/// Carries what one request learned about its session to the code that needs it later in the same request: the session
/// <see cref="BffSessionAuthenticationHandler"/> loaded, and the access token the proxy step obtained for it.
/// </summary>
public static class BffSessionHttpContextExtensions
{
    private static readonly object SessionKey = new();
    private static readonly object AccessTokenKey = new();

    /// <summary>Keeps the session that authenticated the request — the authentication handler's step.</summary>
    public static void SetBffSession(this HttpContext httpContext, BffSession session)
        => httpContext.Items[SessionKey] = session;

    /// <summary>The session that authenticated the request; null on a route no session authenticated (an anonymous one).</summary>
    public static BffSession? GetBffSession(this HttpContext httpContext)
        => httpContext.Items.TryGetValue(SessionKey, out var session) ? session as BffSession : null;

    /// <summary>Keeps the access token obtained for the session — the proxy step's, which the token's transform reads.</summary>
    public static void SetBffAccessToken(this HttpContext httpContext, string accessToken)
        => httpContext.Items[AccessTokenKey] = accessToken;

    /// <summary>The access token the proxy step obtained for the session; null before that step — a proxied route's only.</summary>
    public static string? GetBffAccessToken(this HttpContext httpContext)
        => httpContext.Items.TryGetValue(AccessTokenKey, out var token) ? token as string : null;
}
