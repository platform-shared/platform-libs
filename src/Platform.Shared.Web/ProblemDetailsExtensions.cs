using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace Platform.Shared.Web;

/// <summary>
/// Configures ProblemDetails as the standard error response format with errorCode + traceId enrichment.
/// </summary>
public static class ProblemDetailsExtensions
{
    /// <summary>
    /// Adds ProblemDetails services. Every problem written through them — the status-code pages for a
    /// bare 401/403/404/405/429, <c>Results.Problem</c> — gets the <c>traceId</c>, and the platform
    /// <c>errorCode</c> for its status unless the platform already set its own code.
    /// </summary>
    public static IServiceCollection AddPlatformProblemDetails(this IServiceCollection services)
    {
        services.AddProblemDetails(options =>
        {
            options.CustomizeProblemDetails = ctx =>
            {
                var status = ctx.ProblemDetails.Status ?? ctx.HttpContext.Response.StatusCode;
                ctx.ProblemDetails.Extensions.TryAdd("errorCode", PlatformProblem.CodeForStatus(status));
                ctx.ProblemDetails.Extensions["traceId"] = PlatformProblem.TraceId(ctx.HttpContext);
            };
        });
        return services;
    }
}
