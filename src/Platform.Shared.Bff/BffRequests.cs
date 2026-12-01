using Microsoft.AspNetCore.Http;

namespace Platform.Shared.Bff;

/// <summary>What tells a person's request to a BFF from the app's own: only a person's renews the session's idle time.</summary>
public static class BffRequests
{
    /// <summary>
    /// The header an app sends, with the value <c>1</c>, on a request it makes by itself — a refresh on a timer, the hub's
    /// negotiation — so the session idles on while nobody uses it.
    /// </summary>
    public const string BackgroundHeader = "X-Background";

    /// <summary>Whether the request is the person's: neither marked as the app's own nor a hub's connection.</summary>
    public static bool IsThePersons(HttpContext context) =>
        context.Request.Headers[BackgroundHeader] != "1" && !context.WebSockets.IsWebSocketRequest;
}
