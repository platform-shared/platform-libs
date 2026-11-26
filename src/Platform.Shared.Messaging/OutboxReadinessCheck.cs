using MassTransit.EntityFrameworkCoreIntegration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Platform.Shared.Infrastructure.Persistence;

namespace Platform.Shared.Messaging;

/// <summary>
/// Readiness check of a publisher's transactional outbox: how long its oldest undelivered event has waited. The
/// bus check does not see a broker outage in a service without receive endpoints (one that only publishes), and
/// says nothing of the events piling up in any service; the age of the outbox is the honest signal. Older than
/// <see cref="OutboxReadinessOptions.MaxAge"/> is <c>Degraded</c> — a soft dependency: the events wait, they
/// are not lost. A delivered event leaves the table, so every row is undelivered. The query runs on a probe
/// connection of its own, like the database check.
/// </summary>
internal sealed class OutboxReadinessCheck<TContext>(
    IServiceScopeFactory scopes, IOptions<OutboxReadinessOptions> options, TimeProvider time)
    : IHealthCheck
    where TContext : DbContext
{
    private (string ConnectionString, string Sql)? _query;

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var (connectionString, sql) = _query ??= DescribeQuery();
        if (await ProbeQuery.ScalarAsync(connectionString, sql, cancellationToken) is not DateTime oldest)
        {
            return HealthCheckResult.Healthy();
        }

        var age = time.GetUtcNow().UtcDateTime - oldest;
        return age > options.Value.MaxAge
            ? HealthCheckResult.Degraded($"The oldest undelivered event has waited {age:g}.")
            : HealthCheckResult.Healthy();
    }

    /// <summary>The outbox table and its column as the service's model names them (its naming convention included).</summary>
    private (string ConnectionString, string Sql) DescribeQuery()
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TContext>();
        var outbox = db.Model.FindEntityType(typeof(OutboxMessage))
            ?? throw new InvalidOperationException(
                $"{typeof(TContext).Name} has no outbox: call modelBuilder.AddTransactionalOutboxEntities() in OnModelCreating.");
        var table = StoreObjectIdentifier.Table(outbox.GetTableName()!, outbox.GetSchema());
        var sentTime = outbox.FindProperty(nameof(OutboxMessage.SentTime))!.GetColumnName(table)!;
        var sql = db.GetService<ISqlGenerationHelper>();

        return (db.Database.GetConnectionString()!,
            $"SELECT min({sql.DelimitIdentifier(sentTime)}) FROM {sql.DelimitIdentifier(table.Name, table.Schema)}");
    }
}
