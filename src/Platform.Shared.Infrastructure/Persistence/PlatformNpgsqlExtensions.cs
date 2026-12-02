using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Logging;

namespace Platform.Shared.Infrastructure.Persistence;

/// <summary>The one database configuration of a platform context.</summary>
public static class PlatformNpgsqlExtensions
{
    /// <summary>The table EF Core records the applied migrations in (schema <c>public</c>).</summary>
    public const string MigrationsHistoryTable = "__ef_migrations_history";

    /// <summary>
    /// The configuration a platform context runs with — at run time (<c>AddPlatformDbContext</c>), at design time (the
    /// service's design-time factory, which generates its migrations) and in tests, so a migration describes the schema
    /// the service runs on: PostgreSQL, the migrations history in <c>public.__ef_migrations_history</c>, snake_case names
    /// for every table, column, key and index (the framework's tables too; an explicit <c>ToTable</c> or
    /// <c>HasColumnName</c> still wins) and the platform's own mapping (<see cref="PlatformMapping"/>). EF Core's lines of
    /// a failed command and a failed save come at Debug.
    /// </summary>
    public static DbContextOptionsBuilder UsePlatformNpgsql(this DbContextOptionsBuilder options, string connectionString)
    {
        options
            .UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable(MigrationsHistoryTable, "public"))
            .UseSnakeCaseNamingConvention()
            // A failed command and a failed save are an exception the work's host writes once, with its stack (the HTTP
            // error handler, the bus, the scheduler): EF Core's own Error lines of them would repeat a fault and call a
            // write a unique index refuses - a race answered as a conflict - an error.
            .ConfigureWarnings(warnings => warnings.Log(
                (RelationalEventId.CommandError, LogLevel.Debug),
                (CoreEventId.SaveChangesFailed, LogLevel.Debug)));
        // EF Core takes a convention through an options extension, as the snake_case one comes: the extension adds a
        // plugin to EF's own services, the plugin puts PlatformMappingConvention into the conventions a model is built by.
        ((IDbContextOptionsBuilderInfrastructure)options).AddOrUpdateExtension(
            options.Options.FindExtension<PlatformMappingOptionsExtension>() ?? new PlatformMappingOptionsExtension());
        return options;
    }

    /// <inheritdoc cref="UsePlatformNpgsql(DbContextOptionsBuilder, string)"/>
    public static DbContextOptionsBuilder<TContext> UsePlatformNpgsql<TContext>(
        this DbContextOptionsBuilder<TContext> options, string connectionString)
        where TContext : DbContext
        => (DbContextOptionsBuilder<TContext>)((DbContextOptionsBuilder)options).UsePlatformNpgsql(connectionString);
}
