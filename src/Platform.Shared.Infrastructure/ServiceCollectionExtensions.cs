using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Platform.Shared.Infrastructure.Persistence;
using Platform.Shared.Kernel;

namespace Platform.Shared.Infrastructure;

/// <summary>
/// Registration helpers for Platform.Shared.Infrastructure services.
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers the standard platform interceptors: Auditable, SoftDelete, Outbox.
    /// StateHistory requires a service-specific IStateHistoryWriter — register separately.
    /// </summary>
    public static IServiceCollection AddPlatformInfrastructure(
        this IServiceCollection services)
    {
        services.AddSingleton<AuditableInterceptor>();
        services.AddSingleton<SoftDeleteInterceptor>();

        return services;
    }

    /// <summary>
    /// Configures the DbContext to use all standard platform interceptors and PostgreSQL.
    /// </summary>
    public static DbContextOptionsBuilder UsePlatformDbContext<TContext>(
        this DbContextOptionsBuilder options,
        string connectionString)
        where TContext : DbContext
    {
        var sp = options.Options.FindExtension<CoreOptionsExtension>()?.ApplicationServiceProvider
            ?? throw new InvalidOperationException("Service provider not available. Call after services are built.");

        return options
            .UseNpgsql(connectionString, npgsqlOptions =>
            {
                npgsqlOptions.MigrationsHistoryTable("__ef_migrations_history", "public");
            })
            .AddInterceptors(
                sp.GetRequiredService<AuditableInterceptor>(),
                sp.GetRequiredService<SoftDeleteInterceptor>(),
                sp.GetRequiredService<OutboxInterceptor>()
            );
    }
}