using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Platform.Shared.Web;

/// <summary>
/// Registration helpers: AddPlatformWeb registers IExceptionHandler and ProblemDetails.
/// UsePlatformWeb maps health checks and exception handler middleware.
/// </summary>
public static class WebServiceCollectionExtensions
{
    /// <summary>
    /// Registers standard platform web services: ProblemDetails and ExceptionHandler.
    /// </summary>
    public static IServiceCollection AddPlatformWeb(this IServiceCollection services)
    {
        services.AddHttpContextAccessor();
        services.AddPlatformProblemDetails();
        services.AddSingleton<IExceptionHandler, GlobalExceptionHandler>();
        return services;
    }

    /// <summary>
    /// Maps standard platform endpoints: exception handler middleware and health checks.
    /// </summary>
    public static WebApplication UsePlatformWeb(this WebApplication app)
    {
        app.UseExceptionHandler();
        app.MapPlatformHealthChecks();
        return app;
    }
}
