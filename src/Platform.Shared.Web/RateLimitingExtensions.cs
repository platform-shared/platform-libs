using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Platform.Shared.Web;

/// <summary>
/// Rate limiting for write endpoints (spec §6.1). A global limiter applies a fixed
/// window to write methods (POST/PUT/DELETE) on /api paths, keyed by the authenticated
/// user id (the client IP for anonymous calls). Read endpoints (GET) are not rate-limited.
/// A rejection is a 429 problem with Retry-After. Limits come from configuration (never
/// hardcoded — spec assumption #4).
/// </summary>
public static class RateLimitingExtensions
{
    /// <summary>
    /// Registers the global rate limiter. Limits come from the "RateLimiting" config
    /// section: PermitLimit (default 30), WindowSeconds (default 60).
    /// </summary>
    public static IServiceCollection AddPlatformRateLimiting(
        this IServiceCollection services, IConfiguration configuration)
    {
        var section = configuration.GetSection("RateLimiting");
        var permitLimit = section.GetValue("PermitLimit", 30);
        var windowSeconds = section.GetValue("WindowSeconds", 60);

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

            // Tell the client when it may try again (Retry-After, whole seconds until the window resets).
            // The body is the 429 problem the status-code pages of UsePlatformWeb write.
            options.OnRejected = (context, _) =>
            {
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    context.HttpContext.Response.Headers.RetryAfter =
                        ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
                }

                return ValueTask.CompletedTask;
            };

            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
            {
                var isWrite = HttpMethods.IsPost(context.Request.Method)
                           || HttpMethods.IsPut(context.Request.Method)
                           || HttpMethods.IsDelete(context.Request.Method);

                // Only rate-limit write requests to proxied API paths.
                if (!isWrite || !context.Request.Path.StartsWithSegments("/api"))
                {
                    return RateLimitPartition.GetNoLimiter("no-limit");
                }

                // Partition by user id when authenticated, else by client IP. Check
                // both the legacy ClaimTypes URI and the raw OAuth "sub" claim — see
                // Platform.Shared.Security.UserContext.UserId for why both are needed.
                var userId = context.User.Identity?.IsAuthenticated == true
                    ? context.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value
                        ?? context.User.FindFirst("sub")?.Value
                    : null;
                var key = userId ?? context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

                return RateLimitPartition.GetFixedWindowLimiter(
                    key,
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = permitLimit,
                        Window = TimeSpan.FromSeconds(windowSeconds),
                        QueueLimit = 0
                    });
            });
        });

        return services;
    }

    /// <summary>Enables the rate limiter middleware.</summary>
    public static IApplicationBuilder UsePlatformRateLimiting(this IApplicationBuilder app)
        => app.UseRateLimiter();
}
