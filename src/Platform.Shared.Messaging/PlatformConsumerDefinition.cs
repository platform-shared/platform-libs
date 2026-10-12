using MassTransit;

namespace Platform.Shared.Messaging;

/// <summary>
/// Base consumer definition with sensible defaults: idempotency, retry, DLQ.
/// </summary>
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
