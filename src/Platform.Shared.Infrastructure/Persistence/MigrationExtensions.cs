using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Platform.Shared.Infrastructure.Persistence;

/// <summary>
/// Extension methods for safe database migration with PostgreSQL advisory lock.
/// </summary>
public static class MigrationExtensions
{
    /// <summary>
    /// Applies pending EF Core migrations with an exclusive PostgreSQL advisory lock.
    /// Prevents race conditions when multiple service instances start simultaneously.
    /// Uses a session-level advisory lock (released explicitly) so that <c>Migrate()</c>
    /// can manage its own transactions without nesting inside an outer transaction.
    /// </summary>
    public static void MigrateWithAdvisoryLock(this DatabaseFacade database, long lockId = 42_000_001)
    {
        var strategy = database.CreateExecutionStrategy();

        strategy.Execute(() =>
        {
            // Session-level advisory lock: held until explicitly released, so Migrate()
            // (which opens its own transactions) is not nested inside an outer transaction.
            database.ExecuteSqlRaw("SELECT pg_advisory_lock({0})", lockId);

            try
            {
                database.Migrate();
            }
            finally
            {
                database.ExecuteSqlRaw("SELECT pg_advisory_unlock({0})", lockId);
            }
        });
    }

    /// <summary>
    /// Convenience extension to apply migrations on app startup.
    /// </summary>
    public static IApplicationBuilder ApplyMigrations<TContext>(this IApplicationBuilder app)
        where TContext : DbContext
    {
        using var scope = app.ApplicationServices.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<TContext>();
        dbContext.Database.MigrateWithAdvisoryLock();
        return app;
    }
}
