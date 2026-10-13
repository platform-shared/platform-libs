using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Platform.Shared.Infrastructure.Persistence;

namespace Platform.Shared.Messaging;

/// <summary>
/// Extension methods for configuring MassTransit with Kafka and the EF Core
/// transactional outbox (Bus Outbox).
/// </summary>
public static class MassTransitExtensions
{
    /// <summary>
    /// Adds MassTransit with the EF Core transactional outbox (Bus Outbox) and a Kafka
    /// rider for producing and consuming integration events.
    /// The Bus Outbox (<c>UseBusOutbox</c>) replaces the scoped <c>IPublishEndpoint</c>
    /// with a proxy that writes published messages into the OutboxMessage table within
    /// the same transaction; the background <c>BusOutboxDeliveryService</c> delivers them
    /// to Kafka after commit. The service's DbContext must call
    /// <c>modelBuilder.AddTransactionalOutboxEntities()</c> in OnModelCreating.
    /// Producers and consumers are service-specific: register producers/consumers via
    /// <paramref name="configureRider"/> (e.g. <c>rider.AddProducer&lt;T&gt;(topic)</c>)
    /// and topic endpoints via <paramref name="configureKafka"/>
    /// (e.g. <c>kafka.TopicEndpoint&lt;T&gt;(topic, group, e =&gt; e.ConfigureConsumer&lt;C&gt;(ctx))</c>).
    /// </summary>
    public static IServiceCollection AddPlatformMassTransit<TContext>(
        this IServiceCollection services,
        string kafkaBootstrapServers,
        string consumerGroup,
        Action<IRiderRegistrationConfigurator>? configureRider = null,
        Action<IRiderRegistrationContext, IKafkaFactoryConfigurator>? configureKafka = null)
        where TContext : DbContext
    {
        services.AddScoped<DomainEventDispatcherInterceptor>();

        services.AddMassTransit(x =>
        {
            // The in-memory bus hosts the Bus Outbox (IBusControl/IBus). Kafka is a
            // rider on top of it: producers/consumers go through the rider, while the
            // outbox delivery service needs a bus to publish from.
            x.UsingInMemory();

            x.AddEntityFrameworkOutbox<TContext>(o =>
            {
                o.UsePostgres();
                o.UseBusOutbox();
            });

            x.AddRider(rider =>
            {
                configureRider?.Invoke(rider);

                rider.UsingKafka((ctx, kafka) =>
                {
                    kafka.Host(kafkaBootstrapServers);
                    kafka.ClientId = consumerGroup;

                    configureKafka?.Invoke(ctx, kafka);
                });
            });
        });

        return services;
    }
}
