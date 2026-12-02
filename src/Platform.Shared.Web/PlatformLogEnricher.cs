using System.Diagnostics;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Serilog.Core;
using Serilog.Events;

namespace Platform.Shared.Web;

/// <summary>
/// Adds to every log event <c>TraceId</c> and <c>SpanId</c> of the current activity and <c>UserId</c>, the caller's
/// account — so one action through several services reads as one trace in the log.
/// </summary>
public sealed class PlatformLogEnricher : ILogEventEnricher
{
    private readonly IHttpContextAccessor _httpContextAccessor;

    /// <summary>The enricher, reading the caller from the current request.</summary>
    public PlatformLogEnricher(IHttpContextAccessor httpContextAccessor)
    {
        _httpContextAccessor = httpContextAccessor;
    }

    /// <inheritdoc/>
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
