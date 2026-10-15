using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Platform.Shared.Web;

/// <summary>
/// Standard health check endpoints: /health (liveness, no external deps) and /ready (readiness, checks PostgreSQL/RabbitMQ/Redis).
/// </summary>
public static class HealthCheckExtensions
{
    /// <summary>
    /// Maps /health (liveness — no external dependencies) and /ready (readiness — checks DB/RabbitMQ/Redis).
    /// </summary>
    public static WebApplication MapPlatformHealthChecks(this WebApplication app)
    {
        app.MapGet("/health", () => Results.Ok(new { status = "healthy" })).WithTags("Health");

        app.MapGet("/ready", async ([FromServices] HealthCheckService hc) =>
        {
            var report = await hc.CheckHealthAsync();
            return report.Status == HealthStatus.Healthy
                ? Results.Ok(new { status = "ready" })
                : Results.StatusCode(503);
        }).WithTags("Health");

        return app;
    }
}
