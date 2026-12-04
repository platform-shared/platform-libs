using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Platform.Shared.Infrastructure.Behaviors;
using Platform.Shared.Infrastructure.Persistence;
using Platform.Shared.Kernel.Diagnostics;

namespace Platform.Shared.Infrastructure;

/// <summary>The registrations of the platform's persistence and MediatR pipeline in a service.</summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// The platform's save interceptors — audit, soft delete, state history; scoped, as they read the request's caller —
    /// the clock they stamp by (a registered <see cref="TimeProvider"/>, else the system's) and a mapper that publishes no
    /// event, which a service's own, registered after it, replaces. Called before
    /// <see cref="AddPlatformDbContext{TContext}"/>; the domain events' dispatcher comes with the bus
    /// (<c>AddPlatformMassTransit</c>).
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
    /// The platform's MediatR pipeline, outermost first — <see cref="LoggingBehavior{TRequest,TResponse}"/>,
    /// <see cref="ValidationBehavior{TRequest,TResponse}"/> (the validators the service registers),
    /// <see cref="CacheInvalidationBehavior{TRequest,TResponse}"/>, <see cref="SaveChangesBehavior{TRequest,TResponse}"/>:
    /// the order each of them relies on — and the <c>SlowRequests</c> section.
    /// </summary>
    public static IServiceCollection AddPlatformBehaviors(this IServiceCollection services)
    {
        services.AddSlowRequestOptions();
        services.AddTransient(typeof(IPipelineBehavior<,>), typeof(LoggingBehavior<,>));
        services.AddTransient(typeof(IPipelineBehavior<,>), typeof(ValidationBehavior<,>));
        services.AddTransient(typeof(IPipelineBehavior<,>), typeof(CacheInvalidationBehavior<,>));
        services.AddTransient(typeof(IPipelineBehavior<,>), typeof(SaveChangesBehavior<,>));

        return services;
    }

    /// <summary>
    /// A service's context on the database <c>ConnectionStrings:Default</c> names, configured as
    /// <see cref="PlatformNpgsqlExtensions.UsePlatformNpgsql(DbContextOptionsBuilder, string)"/> says, with the platform's
    /// interceptors — the domain events' dispatcher too where the bus is registered —, the database's readiness check and
    /// its spans and metrics (Npgsql's). The service's design-time factory applies the same configuration, so its
    /// migrations match.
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

        // Npgsql's own instrumentation: each command a span of the work that ran it (a command outside any — a poll — is
        // no trace, by the platform's sampler), the connections' and commands' metrics.
        services.AddOpenTelemetry()
            .WithTracing(tracing => tracing.AddNpgsql())
            .WithMetrics(metrics => metrics.AddNpgsqlInstrumentation());

        return services;
    }

    /// <summary>Binds the <c>SlowRequests</c> section, refusing to start on a threshold that is not positive.</summary>
    public static IServiceCollection AddSlowRequestOptions(this IServiceCollection services)
    {
        services.AddOptions<SlowRequestOptions>()
            .BindConfiguration(SlowRequestOptions.SectionName)
            .Validate(options => options.IsValid, SlowRequestOptions.ThresholdNotPositive)
            .ValidateOnStart();
        return services;
    }
}
