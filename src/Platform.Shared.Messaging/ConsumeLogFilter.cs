using System.Diagnostics;
using MassTransit;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Platform.Shared.Kernel.Diagnostics;

namespace Platform.Shared.Messaging;

/// <summary>
/// One line for every message a consumer took, as the request log writes one for every HTTP request: the message's type
/// and id and how long it took, under the trace of whatever published it — so a trace read in the log viewer shows each
/// consumer's step, a consumer that writes nothing of its own included. Slower than <see cref="SlowRequestOptions.Threshold"/>,
/// it is a Warning. A failure writes nothing here: the bus writes it once, with its stack.
/// </summary>
internal sealed class ConsumeLogFilter<TMessage>(ILoggerFactory loggers, IOptions<SlowRequestOptions> slowRequests)
    : IFilter<ConsumeContext<TMessage>>
    where TMessage : class
{
    /// <summary>The category of the lines, one for every message type, so a level set for it holds for all.</summary>
    public const string Category = "Platform.Shared.Messaging.ConsumeLog";

    private readonly ILogger _logger = loggers.CreateLogger(Category);

    public async Task Send(ConsumeContext<TMessage> context, IPipe<ConsumeContext<TMessage>> next)
    {
        var started = Stopwatch.GetTimestamp();
        await next.Send(context);
        var elapsed = Stopwatch.GetElapsedTime(started);

        if (elapsed > slowRequests.Value.Threshold)
        {
            MessagingLog.ConsumedSlowly(_logger, typeof(TMessage).Name, context.MessageId, elapsed.TotalMilliseconds);
        }
        else
        {
            MessagingLog.Consumed(_logger, typeof(TMessage).Name, context.MessageId, elapsed.TotalMilliseconds);
        }
    }

    public void Probe(ProbeContext context) => context.CreateFilterScope("consumeLog");
}

/// <summary>The bus's own lines, source-generated; a message is named by its type and id, never its content.</summary>
internal static partial class MessagingLog
{
    [LoggerMessage(Level = LogLevel.Information, Message = "Consumed {MessageType} {MessageId} in {Elapsed:0.000} ms")]
    public static partial void Consumed(ILogger logger, string messageType, Guid? messageId, double elapsed);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Consumed {MessageType} {MessageId} slowly, in {Elapsed:0.000} ms")]
    public static partial void ConsumedSlowly(ILogger logger, string messageType, Guid? messageId, double elapsed);
}
