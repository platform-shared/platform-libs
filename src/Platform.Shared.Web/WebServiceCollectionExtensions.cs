using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Platform.Shared.Kernel;

namespace Platform.Shared.Web;

/// <summary>
/// Registration helpers for Platform.Shared.Web services.
/// </summary>
public static class WebServiceCollectionExtensions
{
    /// <summary>
    /// Registers all standard platform web services: ProblemDetails, ExceptionHandler.
    /// </summary>
    public static IServiceCollection AddPlatformWeb(this IServiceCollection services)
    {
        services.AddPlatformProblemDetails();
        services.AddSingleton<IExceptionHandler, GlobalExceptionHandler>();

        return services;
    }

    /// <summary>
    /// Maps standard platform endpoints: health checks.
    /// </summary>
    public static WebApplication UsePlatformWeb(this WebApplication app)
    {
        app.UseExceptionHandler();
        app.MapPlatformHealthChecks();

        return app;
    }
}