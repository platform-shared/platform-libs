using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;

namespace Platform.Shared.Infrastructure.Persistence;

/// <summary>
/// Readiness check of a service's database: a trivial query round-trips on a fresh connection of its own.
/// <list type="bullet">
/// <item>A query, not just opening a connection: an idle pooled connection opens without touching the server,
/// so a database that went away would still look reachable.</item>
/// <item>Its own connection, outside the pool and outside any DbContext: a probe stuck on a server that stopped
/// answering must not leave a hung connection in the pool the service uses, nor block disposing a DbContext.</item>
/// <item>Cancellation ends it at once (no wait for the server to acknowledge a cancel request), and the wait is
/// also bounded on our side — so the platform's per-check timeout really bounds the probe.</item>
/// </list>
/// </summary>
public sealed class DatabaseReadinessCheck(string connectionString) : IHealthCheck
{
    private readonly string _connectionString = new NpgsqlConnectionStringBuilder(connectionString)
    {
        Pooling = false,
        CancellationTimeout = -1
    }.ConnectionString;

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        await QueryAsync(cancellationToken).WaitAsync(cancellationToken);
        return HealthCheckResult.Healthy();
    }

    private async Task QueryAsync(CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand("SELECT 1", connection);
        await command.ExecuteScalarAsync(cancellationToken);
    }
}

/// <summary>Registration of the database readiness check.</summary>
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
