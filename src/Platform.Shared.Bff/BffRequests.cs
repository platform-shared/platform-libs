using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;

namespace Platform.Shared.Bff;

/// <summary>What tells a person's request to a BFF from the app's own: only a person's renews the session's idle time.</summary>
public static class BffRequests
{
    /// <summary>
    /// The header an app sends, with the value <c>1</c>, on a request it makes by itself — a refresh on a timer, the hub's
    /// negotiation — so the session idles on while nobody uses it.
    /// </summary>
    public const string BackgroundHeader = "X-Background";

    /// <summary>Whether the request is the person's: neither marked as the app's own nor a connection (a hub's).</summary>
    public static bool IsThePersons(HttpContext context) =>
        context.Request.Headers[BackgroundHeader] != "1" && !IsAConnection(context);

    /// <summary>
    /// Whether the request opens a connection the proxy carries on — a WebSocket by an HTTP/1.1 upgrade or an HTTP/2
    /// extended CONNECT. Read from the server's own features: the proxy takes them without the WebSocket middleware, so
    /// <c>HttpContext.WebSockets</c> says false here.
    /// </summary>
    public static bool IsAConnection(HttpContext context) =>
        context.Features.Get<IHttpUpgradeFeature>()?.IsUpgradableRequest == true
        || context.Features.Get<IHttpExtendedConnectFeature>()?.IsExtendedConnect == true;
}
