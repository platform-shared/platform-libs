using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Logging;

namespace Platform.Shared.Infrastructure.Persistence;

/// <summary>
/// The one database configuration of a platform DbContext — at run time (<c>AddPlatformDbContext</c>), at design
/// time (the service's <c>IDesignTimeDbContextFactory</c>, which generates its migrations) and in tests — so a
/// migration describes the schema the service really uses: PostgreSQL, the migrations history in
/// <c>public.__ef_migrations_history</c>, and snake_case names for every table, column, key and index — the
/// PostgreSQL convention (an unquoted name folds to lower case), the framework tables included (ASP.NET Identity,
/// OpenIddict, the MassTransit inbox and outbox). An explicit <c>ToTable</c> / <c>HasColumnName</c> still wins. And the
/// platform's own mapping (<see cref="PlatformMapping"/>): every aggregate's optimistic concurrency on <c>xmin</c>, the
/// bound of an auditable entity's "who" columns. EF Core's lines of a failed command and a failed save come at Debug: the
/// host of the work writes the failure once.
/// </summary>
public static class PlatformNpgsqlExtensions
{
    /// <summary>The table EF Core records the applied migrations in (schema <c>public</c>).</summary>
    public const string MigrationsHistoryTable = "__ef_migrations_history";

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

    public static DbContextOptionsBuilder<TContext> UsePlatformNpgsql<TContext>(
        this DbContextOptionsBuilder<TContext> options, string connectionString)
        where TContext : DbContext
        => (DbContextOptionsBuilder<TContext>)((DbContextOptionsBuilder)options).UsePlatformNpgsql(connectionString);
}
