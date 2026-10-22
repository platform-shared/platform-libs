using System.Diagnostics;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Serilog.Core;
using Serilog.Events;

namespace Platform.Shared.Web;

/// <summary>
/// Enriches every log event with distributed-tracing correlation properties:
/// <c>TraceId</c> and <c>SpanId</c> from the current <see cref="Activity"/>, and
/// <c>UserId</c> from the current authenticated principal (via
/// <see cref="IHttpContextAccessor"/>). This makes a single user action traversing
/// multiple services viewable as one coherent stream in Seq (blueprint §13.2).
/// </summary>
public sealed class PlatformLogEnricher : ILogEventEnricher
{
    private readonly IHttpContextAccessor _httpContextAccessor;

    public PlatformLogEnricher(IHttpContextAccessor httpContextAccessor)
    {
        _httpContextAccessor = httpContextAccessor;
    }

    public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory)
    {
        var activity = Activity.Current;

        if (activity is not null)
        {
            logEvent.AddPropertyIfAbsent(propertyFactory.CreateProperty("TraceId", activity.TraceId.ToHexString()));
            logEvent.AddPropertyIfAbsent(propertyFactory.CreateProperty("SpanId", activity.SpanId.ToHexString()));
        }

        var user = _httpContextAccessor.HttpContext?.User;
        // See Platform.Shared.Security.UserContext.UserId for why both the legacy
        // ClaimTypes URI and the raw OAuth "sub" claim must be checked.
        var userId = user?.FindFirstValue(ClaimTypes.NameIdentifier) ?? user?.FindFirstValue("sub");
        if (!string.IsNullOrEmpty(userId))
        {
            logEvent.AddPropertyIfAbsent(propertyFactory.CreateProperty("UserId", userId));
        }
    }
}
