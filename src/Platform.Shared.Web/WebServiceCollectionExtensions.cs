using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Platform.Shared.Web;

/// <summary>
/// Registration helpers: AddPlatformWeb registers the error pipeline (IExceptionHandler, ProblemDetails,
/// binding failures as exceptions). UsePlatformWeb adds its middleware and maps the health checks.
/// </summary>
public static class WebServiceCollectionExtensions
{
    /// <summary>
    /// Registers standard platform web services: ProblemDetails, the ExceptionHandler and the health check
    /// service behind <c>/ready</c> (the platform registrations — database, Redis, bus — add their checks).
    /// </summary>
    public static IServiceCollection AddPlatformWeb(this IServiceCollection services)
    {
        services.AddHttpContextAccessor();
        services.AddPlatformProblemDetails();
        services.AddSingleton<IExceptionHandler, GlobalExceptionHandler>();
        services.AddPlatformHealthChecks();

        // Minimal APIs throw BadHttpRequestException for a request they cannot bind in EVERY environment.
        // The framework default does so only in Development and otherwise answers an empty 400, so a
        // malformed body would never reach GlobalExceptionHandler and its problem shape.
        services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = true);
        return services;
    }

    /// <summary>
    /// Adds the platform error middleware and maps the probes (<c>/health</c>, <c>/ready</c>). Call it FIRST after
    /// <c>Build()</c> — right after <c>UsePlatformRequestLogging</c>, so the request log records the final
    /// status — and before authentication, the rate limiter and the proxy: the error middleware only
    /// covers what runs after it, so anything earlier would fail as an empty 500 and answer a bare
    /// 401/403/429 without a body.
    /// </summary>
    public static WebApplication UsePlatformWeb(this WebApplication app)
    {
        app.UseExceptionHandler();

        // Any error status written without a body (an authentication challenge or forbid, an unknown route,
        // a wrong method, the rate limiter, Results.StatusCode) becomes a ProblemDetails with errorCode +
        // traceId through the ProblemDetails service.
        app.UseStatusCodePages();
        app.MapPlatformHealthChecks();
        return app;
    }
}
