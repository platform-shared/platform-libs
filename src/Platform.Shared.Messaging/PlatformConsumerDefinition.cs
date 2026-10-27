using MassTransit;

namespace Platform.Shared.Messaging;

/// <summary>
/// Superseded: never applied by the platform, and it did not do what it described (only the last retry
/// call takes effect; <c>ConcurrentMessageLimit = 1</c> serializes delivery rather than making a consumer
/// idempotent; <c>ConfigureDeadLetter</c> handles skipped, not faulted, messages). Every endpoint now gets
/// the configurable retry policy (<see cref="ConsumerRetryOptions"/>) from the bus entry points.
/// Kept only for compatibility; removed in 2.0.
/// </summary>
[Obsolete("Every receive endpoint gets the configurable consumer retry policy (ConsumerRetryOptions, Messaging:Retry) from AddPlatformMassTransit / AddPlatformMassTransitConsumers. Removed in 2.0.")]
public abstract class PlatformConsumerDefinition<TConsumer> : ConsumerDefinition<TConsumer>
    where TConsumer : class, IConsumer
{
    protected PlatformConsumerDefinition()
    {
        // At-least-once delivery: every consumer must be idempotent
        Endpoint(e =>
        {
            e.ConcurrentMessageLimit = 1;
        });
    }

    protected override void ConfigureConsumer(
        IReceiveEndpointConfigurator endpointConfigurator,
        IConsumerConfigurator<TConsumer> consumerConfigurator,
        IRegistrationContext context)
    {
        // Retry policy: 3 immediate retries, then 3 with exponential backoff
        endpointConfigurator.UseMessageRetry(r =>
        {
            r.Immediate(3);
            r.Interval(3, TimeSpan.FromSeconds(10));
        });

        // Dead letter queue for messages that exhaust all retries
        endpointConfigurator.ConfigureDeadLetter(x =>
        {
            x.UseFilter(new DeadLetterFilter());
        });
    }
}

/// <summary>
/// Placeholder DLQ filter. Messages that fail after all retries land here.
/// Operational analysis only — business logic never depends on the DLQ.
/// </summary>
internal sealed class DeadLetterFilter : IFilter<ReceiveContext>
{
    public void Probe(ProbeContext context) => context.CreateFilterScope("dead-letter");

    public Task Send(ReceiveContext context, IPipe<ReceiveContext> next)
    {
        return next.Send(context);
    }
}
