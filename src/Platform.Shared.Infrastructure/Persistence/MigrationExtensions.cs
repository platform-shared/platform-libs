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
    /// Checks that the database is the platform's (<see cref="PlatformDatabase"/>), then applies pending EF Core
    /// migrations with an exclusive PostgreSQL advisory lock.
    /// Prevents race conditions when multiple service instances start simultaneously.
    /// Uses a session-level advisory lock (released explicitly) so that <c>Migrate()</c>
    /// can manage its own transactions without nesting inside an outer transaction.
    /// </summary>
    public static void MigrateWithAdvisoryLock(this DatabaseFacade database, long lockId = 42_000_001)
    {
        database.EnsurePlatformDatabase();

        // A session lock belongs to one connection, and each command here would otherwise take whichever pooled
        // connection comes first: with anything else in the process using the pool meanwhile (a host's background
        // services start while its startup code runs), the lock taken on one connection and released on another stays
        // with the first, and every later start waits for it. So one connection is held open for the lock, the
        // migrations and the release.
        database.OpenConnection();
        try
        {
            // Session-level advisory lock: held until explicitly released, so Migrate()
            // (which manages its own transactions) is not nested inside an outer transaction.
            database.ExecuteSqlRaw("SELECT pg_advisory_lock({0})", lockId);

            try
            {
                database.Migrate();
            }
            finally
            {
                database.ExecuteSqlRaw("SELECT pg_advisory_unlock({0})", lockId);
            }
        }
        finally
        {
            database.CloseConnection();
        }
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
