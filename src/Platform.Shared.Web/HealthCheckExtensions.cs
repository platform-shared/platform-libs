using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Platform.Shared.Web;

/// <summary>
/// The process's own probes. <c>/health</c> is liveness: it answers while the process runs and checks nothing
/// else — a dependency outage must never make an orchestrator restart a healthy process. <c>/ready</c> is
/// readiness: it runs the readiness checks the platform registrations add for what they wire (the database,
/// Redis, the message bus) — only the process's own dependencies, never another service — each bounded by
/// <see cref="CheckTimeout"/>, so a hung dependency cannot hang the probe. A hard dependency that fails
/// (Unhealthy) makes the process unready; a soft one (Degraded — the broker, behind the outbox) is reported but
/// keeps it ready. Both are anonymous: the orchestrator probes them without credentials, even where a default
/// policy requires a user.
/// </summary>
public static class HealthCheckExtensions
{
    /// <summary>How long one readiness check may take before it counts as failed.</summary>
    public static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(3);

    /// <summary>
    /// Registers the health check service with the platform's per-check timeout. Called by
    /// <see cref="WebServiceCollectionExtensions.AddPlatformWeb"/>; the platform registrations add the checks.
    /// </summary>
    internal static IServiceCollection AddPlatformHealthChecks(this IServiceCollection services)
    {
        services.AddHealthChecks();

        // Post-configured, so a check registered later or by a library (MassTransit's bus check) gets it too.
        services.PostConfigure<HealthCheckServiceOptions>(options =>
        {
            foreach (var registration in options.Registrations.Where(r => r.Timeout == Timeout.InfiniteTimeSpan))
            {
                registration.Timeout = CheckTimeout;
            }
        });

        return services;
    }

    /// <summary>
    /// Maps <c>/health</c> (liveness) and <c>/ready</c> (readiness): 200 with every check's status (<c>ready</c>,
    /// or <c>degraded</c> while a soft dependency fails), or 503 with the platform problem body
    /// (<c>General.ServiceUnavailable</c>) listing them when a hard one fails.
    /// </summary>
    public static WebApplication MapPlatformHealthChecks(this WebApplication app)
    {
        app.MapGet(ProbeEndpoint.LivenessPath, () => TypedResults.Ok(LivenessReport.Alive))
            .AllowAnonymous()
            .WithMetadata(ProbeEndpoint.Marker, NoDependencyEndpoint.Marker)
            .WithName("GetLiveness")
            .WithSummary("Tell that the process is alive")
            .WithDescription("Answers while the process runs, reading no dependency: an orchestrator's liveness probe.")
            .WithTags(PlatformApiTags.Platform);

        app.MapGet(ProbeEndpoint.ReadinessPath, async Task<Results<Ok<ReadinessReport>, ProblemHttpResult>> (
                [FromServices] HealthCheckService health, HttpContext http) =>
            {
                var readiness = (await health.CheckHealthAsync(http.RequestAborted)).ToReadinessReport();
                if (readiness.Status != ReadinessReport.Unready)
                {
                    return TypedResults.Ok(readiness);
                }

                var problem = PlatformProblem.Create(
                    StatusCodes.Status503ServiceUnavailable, "Not ready", PlatformErrorCodes.ServiceUnavailable, null, http);
                problem.Extensions["checks"] = readiness.Checks;
                return TypedResults.Problem(problem);
            })
            .AllowAnonymous()
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .WithMetadata(ProbeEndpoint.Marker)
            .WithName("GetReadiness")
            .WithSummary("Tell whether the process is ready")
            .WithDescription(
                "Checks the process's dependencies: 200 while each holds — `ready`, or `degraded` while a soft one fails; " +
                "503 with every check in its problem when a hard one fails. An orchestrator's readiness probe.")
            .WithTags(PlatformApiTags.Platform);

        return app;
    }

    /// <summary>
    /// A health report as <c>/ready</c> states it: <see cref="ReadinessReport.Ready"/>,
    /// <see cref="ReadinessReport.Degraded"/> (a soft dependency fails) or <see cref="ReadinessReport.Unready"/> (a
    /// hard one fails), with every check by name. For a process that reports its own readiness elsewhere too (an
    /// operations overview), so both say the same.
    /// </summary>
    public static ReadinessReport ToReadinessReport(this HealthReport report)
    {
        var checks = report.Entries
            .Select(entry => new ReadinessCheck(entry.Key, StatusOf(entry.Value.Status)))
            .OrderBy(check => check.Name, StringComparer.Ordinal)
            .ToList();
        var status = report.Status switch
        {
            HealthStatus.Healthy => ReadinessReport.Ready,
            HealthStatus.Degraded => ReadinessReport.Degraded,
            _ => ReadinessReport.Unready
        };

        return new ReadinessReport(status, checks);
    }

    private static ReadinessCheckStatus StatusOf(HealthStatus status) => status switch
    {
        HealthStatus.Healthy => ReadinessCheckStatus.Healthy,
        HealthStatus.Degraded => ReadinessCheckStatus.Degraded,
        _ => ReadinessCheckStatus.Unhealthy
    };
}

/// <summary>The body of <c>/health</c>: the process runs.</summary>
/// <param name="Status">Always <c>healthy</c> — a process that does not run does not answer.</param>
public sealed record LivenessReport(string Status)
{
    /// <summary>The one answer of a running process.</summary>
    public static readonly LivenessReport Alive = new("healthy");
}

/// <summary>The outcome of one readiness check of a process, without an exception's detail.</summary>
/// <param name="Name">The check's name, as its registration gave it (<c>postgres</c>, <c>redis</c>).</param>
/// <param name="Status">How the dependency it reads stands.</param>
public sealed record ReadinessCheck(string Name, ReadinessCheckStatus Status);

/// <summary>
/// How the dependency a readiness check reads stands: <c>Healthy</c> — it serves; <c>Degraded</c> — it fails, and the
/// process serves without it; <c>Unhealthy</c> — it fails, and the process cannot serve.
/// </summary>
public enum ReadinessCheckStatus
{
    /// <summary>The dependency fails, and the process cannot serve without it.</summary>
    Unhealthy,

    /// <summary>The dependency fails; the process serves without it (a soft dependency, as the broker behind the outbox).</summary>
    Degraded,

    /// <summary>The dependency serves.</summary>
    Healthy
}

/// <summary>
/// A process's readiness, as <c>/ready</c> answers it while the process serves; an unready one answers 503 with its
/// checks in the problem.
/// </summary>
/// <param name="Status">
/// <c>ready</c> — every check holds; <c>degraded</c> — a soft dependency fails and the process serves; <c>unready</c> — a
/// hard one fails, said only by a report made elsewhere (an operations overview): <c>/ready</c> answers 503 then.
/// </param>
/// <param name="Checks">Every readiness check of the process, ordered by name.</param>
public sealed record ReadinessReport(string Status, IReadOnlyList<ReadinessCheck> Checks)
{
    /// <summary>Every check is healthy.</summary>
    public const string Ready = "ready";

    /// <summary>A soft dependency fails; the process still serves.</summary>
    public const string Degraded = "degraded";

    /// <summary>A hard dependency fails; the process does not serve (<c>/ready</c> answers 503).</summary>
    public const string Unready = "unready";
}
