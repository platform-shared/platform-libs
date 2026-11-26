using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Platform.Shared.Infrastructure.Behaviors;
using Platform.Shared.Infrastructure.Persistence;
using Platform.Shared.Kernel.Diagnostics;

namespace Platform.Shared.Infrastructure;

/// <summary>
/// Registration helpers for Platform.Shared.Infrastructure services.
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers the standard platform interceptors as scoped: Auditable, SoftDelete,
    /// StateHistory, plus the default no-op <see cref="IDomainEventMapper"/>.
    /// <see cref="DomainEventDispatcherInterceptor"/> is registered by
    /// <c>AddPlatformMassTransit</c> (it depends on MassTransit's <c>IPublishEndpoint</c>).
    /// Interceptors are scoped because they depend on scoped services
    /// (<c>ICurrentUserProvider</c>, <c>IPublishEndpoint</c>); registering them as
    /// singletons would create a captive dependency.
    /// </summary>
    public static IServiceCollection AddPlatformInfrastructure(
        this IServiceCollection services)
    {
        // The clock the interceptors stamp by; a test replaces it with its own.
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<AuditableInterceptor>();
        services.AddScoped<SoftDeleteInterceptor>();
        services.AddScoped<StateHistoryInterceptor>();
        services.AddScoped<IDomainEventMapper, NullDomainEventMapper>();

        return services;
    }

    /// <summary>
    /// Registers the standard platform MediatR pipeline behaviors:
    /// LoggingBehavior (entry/exit/duration of every request), ValidationBehavior (the request's
    /// FluentValidation validators — the service registers them with <c>AddValidatorsFromAssembly</c>),
    /// optionally CacheInvalidationBehavior (flush collected cache keys after commit), and
    /// SaveChangesBehavior (single SaveChangesAsync at the end of a command).
    /// Registration order matters: Logging → Validation → [CacheInvalidation] → SaveChanges → Handler.
    /// Validation runs before anything else is touched, and its rejection is still logged. CacheInvalidation
    /// sits OUTSIDE SaveChanges so it flushes keys only after the commit succeeds. Pass
    /// <paramref name="withCacheInvalidation"/> = true in services that use <c>AddPlatformRedis</c> and evict
    /// cache entries on writes. SaveChangesBehavior is constrained to
    /// <see cref="Platform.Shared.Kernel.Abstractions.ICommand{TResponse}"/> so queries never trigger persistence.
    /// </summary>
    public static IServiceCollection AddPlatformBehaviors(
        this IServiceCollection services,
        bool withCacheInvalidation = false)
    {
        services.AddSlowRequestOptions();
        services.AddTransient(typeof(IPipelineBehavior<,>), typeof(LoggingBehavior<,>));
        services.AddTransient(typeof(IPipelineBehavior<,>), typeof(ValidationBehavior<,>));

        if (withCacheInvalidation)
        {
            services.AddTransient(typeof(IPipelineBehavior<,>), typeof(CacheInvalidationBehavior<,>));
        }

        services.AddTransient(typeof(IPipelineBehavior<,>), typeof(SaveChangesBehavior<,>));

        return services;
    }

    /// <summary>
    /// Single entry point for registering a service DbContext with PostgreSQL and all
    /// standard platform interceptors. Services must never call bare
    /// <c>UseNpgsql</c> — this method applies the platform database configuration
    /// (<see cref="PlatformNpgsqlExtensions.UsePlatformNpgsql(DbContextOptionsBuilder, string)"/>: snake_case names,
    /// the migrations history table), wires Audit, SoftDelete and StateHistory
    /// interceptors, plus the domain-event dispatcher when MassTransit is configured, and the
    /// database's readiness check (<c>/ready</c>). The service's design-time factory applies the same
    /// configuration, so its migrations match. The database is the one <c>ConnectionStrings:Default</c> names.
    /// </summary>
    /// <exception cref="InvalidOperationException">When <c>ConnectionStrings:Default</c> is missing or empty.</exception>
    public static IServiceCollection AddPlatformDbContext<TContext>(
        this IServiceCollection services,
        IConfiguration configuration)
        where TContext : DbContext
    {
        var connectionString = PlatformConnectionString.Read(configuration);
        services.AddDbContext<TContext>((sp, options) =>
        {
            options.UsePlatformNpgsql(connectionString);

            var interceptors = new List<IInterceptor>
            {
                sp.GetRequiredService<AuditableInterceptor>(),
                sp.GetRequiredService<SoftDeleteInterceptor>(),
                sp.GetRequiredService<StateHistoryInterceptor>()
            };

            // Registered by AddPlatformMassTransit; absent when the service has no bus.
            var dispatcher = sp.GetService<DomainEventDispatcherInterceptor>();
            if (dispatcher is not null)
            {
                interceptors.Add(dispatcher);
            }

            options.AddInterceptors(interceptors);
        });

        // Register the base DbContext type so SaveChangesBehavior can resolve it.
        services.AddScoped<DbContext>(sp => sp.GetRequiredService<TContext>());

        services.AddHealthChecks().AddPlatformDatabaseCheck(connectionString);

        return services;
    }

    /// <summary>Binds the <c>SlowRequests</c> section, refusing to start on a threshold that is not positive.</summary>
    internal static IServiceCollection AddSlowRequestOptions(this IServiceCollection services)
    {
        services.AddOptions<SlowRequestOptions>()
            .BindConfiguration(SlowRequestOptions.SectionName)
            .Validate(options => options.Threshold > TimeSpan.Zero, "SlowRequests:Threshold must be positive.")
            .ValidateOnStart();
        return services;
    }
}
