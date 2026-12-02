using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace Platform.Shared.Infrastructure.Persistence;

/// <summary>A service's migrations at its start.</summary>
public static class MigrationExtensions
{
    /// <summary>
    /// Checks that the database is the platform's, then applies the pending migrations under an exclusive PostgreSQL
    /// advisory lock — the history table made first, so an empty database logs no failed command; an instance starting
    /// at the same time waits until the first has migrated. <paramref name="lockId"/> is unique among the advisory locks
    /// taken on that database.
    /// </summary>
    /// <exception cref="InvalidOperationException">When the database is not the platform's (<see cref="PlatformDatabase"/>).</exception>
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
                // Npgsql learns whether the history table exists by reading it (its Exists() is always true) and catches
                // the missing table's error — after EF has logged the failed command as an Error. The table made first,
                // as Migrate itself makes it, leaves that read nothing to fail on.
                database.GetService<IHistoryRepository>().CreateIfNotExists();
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
    /// Migrates the database of <typeparamref name="TContext"/> at the app's start, as
    /// <see cref="MigrateWithAdvisoryLock"/> does — waiting while another instance migrates.
    /// </summary>
    /// <exception cref="InvalidOperationException">When the database is not the platform's (<see cref="PlatformDatabase"/>).</exception>
    public static IApplicationBuilder ApplyMigrations<TContext>(this IApplicationBuilder app)
        where TContext : DbContext
    {
        using var scope = app.ApplicationServices.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<TContext>();
        dbContext.Database.MigrateWithAdvisoryLock();
        return app;
    }
}
