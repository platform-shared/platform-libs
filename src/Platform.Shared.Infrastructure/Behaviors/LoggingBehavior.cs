using System.Diagnostics;
using MediatR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Platform.Shared.Kernel.Diagnostics;

namespace Platform.Shared.Infrastructure.Behaviors;

/// <summary>
/// Cross-cutting logging pipeline behavior: the entry, the exit and the duration of every MediatR request (Command/Query).
/// Handlers keep only business-event logs. Registered before ValidationBehavior so validation short-circuits are seen too.
/// <list type="bullet">
/// <item>The entry is Debug. The exit of a command is Information — it is what happened in the system; the exit of a query
/// is Debug — the request log already has a line for it under the same trace id.</item>
/// <item>A request slower than <see cref="SlowRequestOptions.Threshold"/> is a Warning, naming the handler (a consumer has
/// no request log, so this is where its slowness shows).</item>
/// <item>A request refused through the <see cref="Result"/> it returns is a Warning naming its error codes: nothing else
/// writes such a refusal.</item>
/// <item>A request that throws ends here with a Debug line only. What hosts it writes the failure — the HTTP error handler
/// (a rejection as one Warning, a fault as one Error with its stack), the bus (a fault with its stack), the scheduler —
/// so a line here would be a second one of the same failure, with a second stack.</item>
/// </list>
/// </summary>
public sealed class LoggingBehavior<TRequest, TResponse>(
    ILogger<LoggingBehavior<TRequest, TResponse>> logger,
    IOptions<SlowRequestOptions> slowRequests)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
{
    private static readonly bool IsCommand = typeof(TRequest).GetInterfaces()
        .Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(ICommand<>));

    public async Task<TResponse> Handle(
        TRequest request,
        RequestHandlerDelegate<TResponse> next,
        CancellationToken ct)
    {
        var requestName = typeof(TRequest).Name;
        RequestLog.Handling(logger, requestName);
        var stopwatch = Stopwatch.StartNew();

        TResponse response;
        try
        {
            response = await next();
        }
        catch (Exception ex)
        {
            // The name of what was thrown is read only when the line is written (Debug is off in production).
            if (logger.IsEnabled(LogLevel.Debug))
            {
                var thrown = ex.GetType().Name;
                RequestLog.Threw(logger, requestName, stopwatch.ElapsedMilliseconds, thrown);
            }

            throw;
        }

        stopwatch.Stop();
        var threshold = slowRequests.Value.Threshold;
        if (response is Result { IsFailure: true } refused)
        {
            RequestLog.Refused(
                logger, requestName, stopwatch.ElapsedMilliseconds, string.Join(", ", refused.Errors.Select(e => e.Code)));
        }
        else if (stopwatch.Elapsed > threshold)
        {
            RequestLog.Slow(logger, requestName, stopwatch.ElapsedMilliseconds, (long)threshold.TotalMilliseconds);
        }
        else
        {
            RequestLog.Handled(
                logger, IsCommand ? LogLevel.Information : LogLevel.Debug, requestName, stopwatch.ElapsedMilliseconds);
        }

        return response;
    }
}

/// <summary>The lines <see cref="LoggingBehavior{TRequest,TResponse}"/> writes.</summary>
internal static partial class RequestLog
{
    [LoggerMessage(Level = LogLevel.Debug, Message = "Handling {RequestName}")]
    public static partial void Handling(ILogger logger, string requestName);

    [LoggerMessage(Message = "Handled {RequestName} in {ElapsedMs}ms")]
    public static partial void Handled(ILogger logger, LogLevel level, string requestName, long elapsedMs);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Slow {RequestName} took {ElapsedMs}ms, over the {ThresholdMs}ms threshold")]
    public static partial void Slow(ILogger logger, string requestName, long elapsedMs, long thresholdMs);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Refused {RequestName} after {ElapsedMs}ms with {ErrorCodes}")]
    public static partial void Refused(ILogger logger, string requestName, long elapsedMs, string errorCodes);

    [LoggerMessage(Level = LogLevel.Debug, Message = "{RequestName} threw {ExceptionType} after {ElapsedMs}ms")]
    public static partial void Threw(ILogger logger, string requestName, long elapsedMs, string exceptionType);
}
