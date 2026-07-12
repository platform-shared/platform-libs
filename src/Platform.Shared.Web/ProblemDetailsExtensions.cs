using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace Platform.Shared.Web;

/// <summary>
/// Configures ProblemDetails as the standard error response format.
/// </summary>
public static class ProblemDetailsExtensions
{
    /// <summary>
    /// Adds ProblemDetails services and configures the default problem details factory.
    /// </summary>
    public static IServiceCollection AddPlatformProblemDetails(this IServiceCollection services)
    {
        services.AddProblemDetails(options =>
        {
            options.CustomizeProblemDetails = ctx =>
            {
                ctx.ProblemDetails.Extensions["traceId"] = ctx.HttpContext.TraceIdentifier;
            };
        });

        return services;
    }
}