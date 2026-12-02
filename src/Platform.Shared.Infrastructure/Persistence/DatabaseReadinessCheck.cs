using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Platform.Shared.Infrastructure.Persistence;

/// <summary>
/// Readiness check of a service's database: a trivial query round-trips on a probe connection of its own
/// (<see cref="ProbeQuery"/>). A query, not just opening a connection: an idle pooled connection opens without
/// touching the server, so a database that went away would still look reachable.
/// </summary>
public sealed class DatabaseReadinessCheck(string connectionString) : IHealthCheck
{
    /// <inheritdoc/>
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        await ProbeQuery.ScalarAsync(connectionString, "SELECT 1", cancellationToken);
        return HealthCheckResult.Healthy();
    }
}

/// <summary>The readiness check of a service's database, as <c>/ready</c> names it.</summary>
public static class DatabaseReadinessCheckExtensions
{
    /// <summary>The name of the database readiness check in <c>/ready</c>.</summary>
    public const string Name = "postgres";

    /// <summary>
    /// Adds the readiness check of the database at <paramref name="connectionString"/>. <c>AddPlatformDbContext</c>
    /// calls it; a service that registers its DbContext another way calls it itself.
    /// </summary>
    public static IHealthChecksBuilder AddPlatformDatabaseCheck(this IHealthChecksBuilder builder, string connectionString)
        => builder.Add(new HealthCheckRegistration(
            Name, _ => new DatabaseReadinessCheck(connectionString), failureStatus: null, tags: null));
}
