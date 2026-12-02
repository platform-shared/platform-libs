using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace Platform.Shared.Bff;

/// <summary>
/// The first step of the proxy pipeline: obtains the session's access token (silently refreshed when near expiry)
/// before the proxy forwards the request; <see cref="TokenPropagationTransform"/> then attaches it. It runs here and not
/// inside the transform because YARP turns any exception a transform throws into a bare 502 — here a failure flows
/// through the platform error middleware like anywhere else (an unreachable identity provider → 502
/// <c>General.UpstreamFailure</c>, a failing session store → its typed error). The default policy guarantees a session;
/// when the identity provider no longer accepts its refresh token the session is dead: it is deleted, the cookie cleared
/// and the request answered 401 without being proxied. In an application with a session cap, a proxied connection (a
/// hub's WebSocket, checked at its start only) ends once its session is gone — capped, idle or ended.
/// </summary>
public sealed class SessionAccessTokenMiddleware(
    RequestDelegate next, BffApplication application, IOptions<BffOptions> options, TimeProvider clock)
{
    /// <summary>
    /// Passes the request on with the session's fresh access token — a capped session's connection watched until it
    /// ends — or answers 401 for a session the identity provider ended.
    /// </summary>
    /// <exception cref="InvalidOperationException">When no session authenticated the request — a pipeline built wrong.</exception>
    public async Task InvokeAsync(HttpContext context, ITokenService tokenService, ISessionStore sessionStore)
    {
        var session = context.GetBffSession()
            ?? throw new InvalidOperationException(
                "A request reached the proxy without a BFF session; the default authorization policy must require one.");

        var accessToken = await tokenService.GetFreshAccessTokenAsync(session, context.RequestAborted);
        if (accessToken is null)
        {
            await sessionStore.DeleteAsync(session, context.RequestAborted);
            context.Response.Cookies.Delete(application.SessionCookieName);
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        context.SetBffAccessToken(accessToken);
        if (!BffRequests.IsAConnection(context) || options.Value.SessionAbsoluteExpiration is null)
        {
            await next(context);
            return;
        }

        using var proxied = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
        var watch = EndWithItsSessionAsync(context, session, sessionStore, proxied.Token);
        try
        {
            await next(context);
        }
        finally
        {
            await proxied.CancelAsync();
            await watch;
        }
    }

    /// <summary>Aborts the connection once its session is gone, checking every <see cref="BffOptions.SessionCheckInterval"/>.</summary>
    private async Task EndWithItsSessionAsync(HttpContext context, BffSession session, ISessionStore sessionStore, CancellationToken ct)
    {
        using var timer = new PeriodicTimer(options.Value.SessionCheckInterval, clock);
        try
        {
            while (await timer.WaitForNextTickAsync(ct))
            {
                if (await sessionStore.GetAsync(session.StoreKey, ct) is null)
                {
                    context.Abort();
                    return;
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // The connection ended by itself: nothing to watch any more.
        }
    }
}
