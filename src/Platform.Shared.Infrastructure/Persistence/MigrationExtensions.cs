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
    /// </summary>
    public static void MigrateWithAdvisoryLock(this DatabaseFacade database, long lockId = 42_000_001)
    {
        var strategy = database.CreateExecutionStrategy();

        strategy.Execute(() =>
        {
            using var transaction = database.BeginTransaction();

            try
            {
                // Acquire exclusive advisory lock
                database.ExecuteSqlRaw("SELECT pg_advisory_xact_lock({0})", lockId);

                // Apply migrations
                database.Migrate();

                transaction.Commit();
                // Lock is released automatically on transaction commit (xact lock)
            }
            catch
            {
                transaction.Rollback();
                throw;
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
