using System.Collections.Concurrent;
using MassTransit;

namespace Platform.Shared.IntegrationTests;

/// <summary>
/// The deliveries a bus has finished — received and acknowledged to the broker — by message id: once a delivery counts
/// here, whatever its consumer was going to do is done, so a test watches for it instead of waiting.
/// </summary>
internal sealed class FinishedDeliveries : IReceiveObserver
{
    private readonly ConcurrentDictionary<Guid, int> _done = new();

    public int Done(Guid messageId) => _done.GetValueOrDefault(messageId);

    public Task PostReceive(ReceiveContext context)
    {
        if (context.GetMessageId() is { } messageId)
        {
            _done.AddOrUpdate(messageId, 1, (_, count) => count + 1);
        }

        return Task.CompletedTask;
    }

    public Task PreReceive(ReceiveContext context) => Task.CompletedTask;

    public Task PostConsume<T>(ConsumeContext<T> context, TimeSpan duration, string consumerType)
        where T : class => Task.CompletedTask;

    public Task ConsumeFault<T>(ConsumeContext<T> context, TimeSpan duration, string consumerType, Exception exception)
        where T : class => Task.CompletedTask;

    public Task ReceiveFault(ReceiveContext context, Exception exception) => Task.CompletedTask;
}
