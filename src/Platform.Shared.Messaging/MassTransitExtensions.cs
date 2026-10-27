using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Platform.Shared.Infrastructure.Persistence;
using Platform.Shared.Kernel.Serialization;

namespace Platform.Shared.Messaging;

/// <summary>
/// Extension methods for configuring MassTransit with RabbitMQ and the EF Core
/// transactional outbox (Bus Outbox).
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
    /// message type). Producers need no explicit registration — publishing via
    /// <c>IPublishEndpoint</c> routes by message type through the exchange.
    /// </summary>
    public static IServiceCollection AddPlatformMassTransit<TContext>(
        this IServiceCollection services,
        string rabbitMqHost,
        Action<IBusRegistrationConfigurator>? configureConsumers = null)
        where TContext : DbContext
    {
        services.AddScoped<DomainEventDispatcherInterceptor>();

        services.AddMassTransit(x =>
        {
            configureConsumers?.Invoke(x);

            x.AddEntityFrameworkOutbox<TContext>(o =>
            {
                o.UsePostgres();
                o.UseBusOutbox();
            });

            x.UsingRabbitMq((ctx, cfg) =>
            {
                cfg.Host(rabbitMqHost);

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
            });
        });

        return services;
    }
}
