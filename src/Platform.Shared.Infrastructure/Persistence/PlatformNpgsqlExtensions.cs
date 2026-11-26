using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace Platform.Shared.Infrastructure.Persistence;

/// <summary>
/// The one database configuration of a platform DbContext — at run time (<c>AddPlatformDbContext</c>), at design
/// time (the service's <c>IDesignTimeDbContextFactory</c>, which generates its migrations) and in tests — so a
/// migration describes the schema the service really uses: PostgreSQL, the migrations history in
/// <c>public.__ef_migrations_history</c>, and snake_case names for every table, column, key and index — the
/// PostgreSQL convention (an unquoted name folds to lower case), the framework tables included (ASP.NET Identity,
/// OpenIddict, the MassTransit inbox and outbox). An explicit <c>ToTable</c> / <c>HasColumnName</c> still wins. And the
/// platform's own mapping (<see cref="PlatformMapping"/>): every aggregate's optimistic concurrency on <c>xmin</c>, the
/// bound of an auditable entity's "who" columns.
/// </summary>
public static class PlatformNpgsqlExtensions
{
    /// <summary>The table EF Core records the applied migrations in (schema <c>public</c>).</summary>
    public const string MigrationsHistoryTable = "__ef_migrations_history";

    public static DbContextOptionsBuilder UsePlatformNpgsql(this DbContextOptionsBuilder options, string connectionString)
    {
        options
            .UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable(MigrationsHistoryTable, "public"))
            .UseSnakeCaseNamingConvention();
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
