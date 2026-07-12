using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Platform.Shared.Web;

/// <summary>
/// Standard health check endpoint registration.
/// </summary>
public static class HealthCheckExtensions
{
    /// <summary>
    /// Registers /health (liveness) and /ready (readiness) endpoints.
    /// /health must be fast and have no external dependencies.
    /// /ready checks PostgreSQL, Kafka, Redis — registered per service.
    /// </summary>
    public static WebApplication MapPlatformHealthChecks(this WebApplication app)
    {
        app.MapGet("/health", () => Results.Ok(new { status = "healthy" }))
            .WithTags("Health");

        app.MapGet("/ready", async (HealthCheckService healthCheck) =>
        {
            var report = await healthCheck.CheckHealthAsync();
            return report.Status == HealthStatus.Healthy
                ? Results.Ok(new { status = "ready" })
                : Results.StatusCode(503);
        }).WithTags("Health");

        return app;
    }
}