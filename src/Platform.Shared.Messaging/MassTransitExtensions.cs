using MassTransit;
using Microsoft.Extensions.DependencyInjection;
using Platform.Shared.Contracts;

namespace Platform.Shared.Messaging;

/// <summary>
/// Extension methods for configuring MassTransit with Kafka.
/// </summary>
public static class MassTransitExtensions
{
    /// <summary>
    /// Adds MassTransit with Kafka rider for both producing and consuming integration events.
    /// </summary>
    /// <summary>
    /// Adds MassTransit with Kafka rider for producing and consuming integration events.
    /// </summary>
    public static IServiceCollection AddPlatformKafka(
        this IServiceCollection services,
        string kafkaBootstrapServers,
        string consumerGroup,
        Action<IRiderRegistrationContext, IKafkaFactoryConfigurator>? configureRider = null)
    {
        services.AddMassTransit(x =>
        {
            x.UsingInMemory((ctx, cfg) =>
            {
                cfg.ConfigureEndpoints(ctx);
            });

            x.AddRider(rider =>
            {
                rider.AddProducer<IntegrationEvent>("default");

                rider.UsingKafka((ctx, kafka) =>
                {
                    kafka.Host(kafkaBootstrapServers);
                    kafka.ClientId = consumerGroup;

                    configureRider?.Invoke(ctx, kafka);
                });
            });
        });

        return services;
    }
}
