using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Platform.Shared.Web;

/// <summary>
/// Rate limiting of the API: a fixed window on the <c>/api</c> paths, kept per signed-in account, else per client
/// network; writes (POST, PUT, PATCH, DELETE) and reads (GET, HEAD) each have a limit of their own, counted apart, so a
/// burst of searches never eats the writes' budget. A refusal is a 429 problem with <c>Retry-After</c>.
/// </summary>
public static class RateLimitingExtensions
{
    /// <summary>
    /// Registers the global rate limiter with the limits of <see cref="RateLimitingOptions"/> (the
    /// <c>RateLimiting</c> section; a limit or a window that is not positive stops the start).
    /// </summary>
    public static IServiceCollection AddPlatformRateLimiting(
        this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<RateLimitingOptions>()
            .Bind(configuration.GetSection(RateLimitingOptions.SectionName))
            .Validate(o => o.PermitLimit > 0, MustBePositive(nameof(RateLimitingOptions.PermitLimit)))
            .Validate(o => o.WindowSeconds > 0, MustBePositive(nameof(RateLimitingOptions.WindowSeconds)))
            .Validate(o => o.ReadPermitLimit > 0, MustBePositive(nameof(RateLimitingOptions.ReadPermitLimit)))
            .Validate(o => o.ReadWindowSeconds > 0, MustBePositive(nameof(RateLimitingOptions.ReadWindowSeconds)))
            .ValidateOnStart();

        services.AddRateLimiter(_ => { });
        services.AddSingleton<ApiRateLimit>();
        services.AddOptions<RateLimiterOptions>().Configure<IOptions<RateLimitingOptions>>((options, settings) =>
        {
            var limits = settings.Value;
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
                var method = context.Request.Method;
                if (!ApiRateLimit.Counts(method, context.Request.Path))
                {
                    return RateLimitPartition.GetNoLimiter("no-limit");
                }

                // Partition by user id when authenticated, else by the client's network (an IPv6 client by its /64; a
                // request naming no address is an error, never a key every such request shares).
                var userId = context.User.Identity?.IsAuthenticated == true ? TokenSubject.Of(context.User) : null;
                var key = userId ?? ClientNetworks.OfRequest(context);

                return ApiRateLimit.IsWrite(method)
                    ? RateLimitPartition.GetFixedWindowLimiter(
                        "write:" + key,
                        _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = limits.PermitLimit,
                            Window = TimeSpan.FromSeconds(limits.WindowSeconds),
                            QueueLimit = 0
                        })
                    : RateLimitPartition.GetFixedWindowLimiter(
                        "read:" + key,
                        _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = limits.ReadPermitLimit,
                            Window = TimeSpan.FromSeconds(limits.ReadWindowSeconds),
                            QueueLimit = 0
                        });
            });
        });

        return services;
    }

    /// <summary>
    /// Whether the API's limiter (<see cref="AddPlatformRateLimiting"/>) counts a request of <paramref name="method"/> to
    /// <paramref name="path"/> in the process whose services these are — never where the process registers none. What the
    /// API document says of a route: it may answer 429.
    /// </summary>
    public static bool CountsAnApiRequest(this IServiceProvider services, string method, PathString path) =>
        services.GetService<ApiRateLimit>() is not null && ApiRateLimit.Counts(method, path);

    private static string MustBePositive(string key) => $"{RateLimitingOptions.SectionName}:{key} must be positive.";

    /// <summary>
    /// The limiter in the pipeline — after authentication, which names the caller a limit is kept for, and before the
    /// endpoints.
    /// </summary>
    public static IApplicationBuilder UsePlatformRateLimiting(this IApplicationBuilder app)
        => app.UseRateLimiter();
}

/// <summary>
/// Which requests the platform's limiter counts — what it decides and what the API document says. Registered by
/// <see cref="RateLimitingExtensions.AddPlatformRateLimiting"/>: a process that has it limits its API.
/// </summary>
internal sealed class ApiRateLimit
{
    // Only the API's paths are limited — not the process endpoints, the sign-in or the hub.
    private const string LimitedPrefix = "/api";

    public static bool IsWrite(string method) =>
        HttpMethods.IsPost(method) || HttpMethods.IsPut(method) || HttpMethods.IsPatch(method) || HttpMethods.IsDelete(method);

    public static bool Counts(string method, PathString path) =>
        (IsWrite(method) || HttpMethods.IsGet(method) || HttpMethods.IsHead(method)) && path.StartsWithSegments(LimitedPrefix);
}
