using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Platform.Shared.Infrastructure.Persistence;
using Platform.Shared.Kernel.Serialization;

namespace Platform.Shared.Messaging;

/// <summary>
/// Extension methods for configuring MassTransit with RabbitMQ: the platform JSON policy, one queue per
/// consumer per service, the configurable consumer retry policy (<see cref="ConsumerRetryOptions"/>) on every
/// endpoint, one trace across the broker (<see cref="BusTracing"/>), and — for a service that publishes —
/// the EF Core transactional outbox (Bus Outbox).
/// </summary>
public static class MassTransitExtensions
{
    /// <summary>
    /// Adds MassTransit with RabbitMQ and the EF Core transactional outbox (Bus Outbox).
    /// The Bus Outbox (<c>UseBusOutbox</c>) replaces the scoped <c>IPublishEndpoint</c>
    /// with a proxy that writes published messages into the OutboxMessage table within
    /// the same transaction; the background <c>BusOutboxDeliveryService</c> delivers them
    /// to RabbitMQ after commit. The service's DbContext must call
    /// <c>modelBuilder.AddTransactionalOutboxEntities()</c> in OnModelCreating.
    /// Consumers are registered via <paramref name="configureConsumers"/> and their
    /// receive endpoints are configured with <c>ConfigureEndpoints</c> (routing by
    /// message type), each with the consumer retry policy from <c>Messaging:Retry</c> and the consumer outbox
    /// (inbox de-duplication + publish on commit). Producers need no explicit registration — publishing via
    /// <c>IPublishEndpoint</c> routes by message type through the exchange. The outbox gets its readiness check
    /// (<see cref="OutboxReadinessCheck{TContext}"/>, <c>Messaging:Outbox</c>). The broker is the one
    /// <see cref="BrokerOptions"/> names (the <c>RabbitMQ</c> section; a missing host stops the start).
    /// </summary>
    public static IServiceCollection AddPlatformMassTransit<TContext>(
        this IServiceCollection services,
        IConfiguration configuration,
        Action<IBusRegistrationConfigurator>? configureConsumers = null)
        where TContext : DbContext
    {
        services.AddScoped<DomainEventDispatcherInterceptor>();

        services.AddOptions<OutboxReadinessOptions>()
            .BindConfiguration(OutboxReadinessOptions.SectionName)
            .Validate(options => options.MaxAge > TimeSpan.Zero, $"{OutboxReadinessOptions.SectionName}:MaxAge must be positive.")
            .ValidateOnStart();
        services.AddSingleton<OutboxReadinessCheck<TContext>>();
        services.AddHealthChecks().Add(new HealthCheckRegistration(
            OutboxReadinessOptions.CheckName,
            sp => sp.GetRequiredService<OutboxReadinessCheck<TContext>>(),
            HealthStatus.Degraded,
            tags: null));

        return AddBus<TContext>(services, configuration, configureConsumers, publishes: true);
    }

    /// <summary>
    /// Adds MassTransit with RabbitMQ for a service that only consumes — it publishes nothing — with the same JSON
    /// policy, endpoint naming, consumer retry policy and broker settings as <see cref="AddPlatformMassTransit{TContext}"/>,
    /// and the same transactional inbox in its database (<typeparamref name="TContext"/>, with
    /// <c>modelBuilder.AddTransactionalOutboxEntities()</c>): a redelivered message is consumed once. No bus outbox —
    /// nothing polls an outbox the service never writes to — and so no outbox readiness check.
    /// </summary>
    public static IServiceCollection AddPlatformMassTransitConsumers<TContext>(
        this IServiceCollection services,
        IConfiguration configuration,
        Action<IBusRegistrationConfigurator> configureConsumers)
        where TContext : DbContext
        => AddBus<TContext>(services, configuration, configureConsumers, publishes: false);

    private static IServiceCollection AddBus<TContext>(
        IServiceCollection services,
        IConfiguration configuration,
        Action<IBusRegistrationConfigurator>? configureConsumers,
        bool publishes)
        where TContext : DbContext
    {
        BusTracing.Register(services);
        AddBrokerOptions(services, configuration);
        // The clock the events are stamped by and the outbox's age is measured with.
        services.TryAddSingleton(TimeProvider.System);

        services.AddMassTransit(x =>
        {
            configureConsumers?.Invoke(x);

            x.AddEntityFrameworkOutbox<TContext>(o =>
            {
                o.UsePostgres();
                if (publishes)
                {
                    o.UseBusOutbox();
                }
            });

            ConsumerRetry.Register(services, x);
            ReportBusFailureAsDegraded(x);

            // A consumer commits through the transactional outbox: the inbox recognises a redelivered message by its
            // MessageId and consumes it once, and the events a consumer's aggregates raise leave only when its change
            // commits (published from a consumer they would otherwise go straight to the broker, before the commit).
            // Added after the retry, so each attempt is its own transaction.
            x.AddConfigureEndpointsCallback((context, _, endpoint) => endpoint.UseEntityFrameworkOutbox<TContext>(context));
            x.UsingRabbitMq(ConfigureRabbitMq);
        });

        return services;
    }

    private static void AddBrokerOptions(IServiceCollection services, IConfiguration configuration)
        => services.AddOptions<BrokerOptions>()
            .Bind(configuration.GetSection(BrokerOptions.SectionName))
            .Validate(
                o => !string.IsNullOrWhiteSpace(o.Host),
                $"{BrokerOptions.SectionName}:{nameof(BrokerOptions.Host)} is required.")
            .ValidateOnStart();

    /// <summary>
    /// The broker is a soft dependency for readiness: while it is down a service still serves its HTTP traffic
    /// (published events wait in the outbox, consumers resume when it is back), and taking every service out of
    /// rotation for a broker outage would turn one failure into a platform-wide one. So MassTransit's bus check
    /// reports a failing bus as <c>Degraded</c> — visible in <c>/ready</c> and the systems overview — and never
    /// makes the service unready.
    /// </summary>
    private static void ReportBusFailureAsDegraded(IBusRegistrationConfigurator bus)
        => bus.ConfigureHealthCheckOptions(options => options.MinimalFailureStatus = HealthStatus.Degraded);

    private static void ConfigureRabbitMq(IBusRegistrationContext ctx, IRabbitMqBusFactoryConfigurator cfg)
    {
        cfg.Host(ctx.GetRequiredService<IOptions<BrokerOptions>>().Value.Host);

        // The bus serializes with the one platform JSON policy (resolved from DI; falls back to
        // the defaults if AddPlatformJson was not called), so bus payloads match HTTP and SignalR.
        cfg.ConfigureJsonSerializerOptions(options =>
        {
            (ctx.GetService<PlatformJsonPolicy>() ?? PlatformJsonPolicy.Default).Apply(options);
            return options;
        });

        // Include the namespace in endpoint names so each service gets its own
        // queue per consumer. Without this, two services consuming the same
        // message type (e.g. OrderPlaced in Billing + Shipping) would share
        // one queue and round-robin messages — only one of them would receive
        // each event. The namespace already contains the service name, so
        // endpoint names become unique per service automatically.
        cfg.ConfigureEndpoints(ctx, new DefaultEndpointNameFormatter(includeNamespace: true));
    }
}
