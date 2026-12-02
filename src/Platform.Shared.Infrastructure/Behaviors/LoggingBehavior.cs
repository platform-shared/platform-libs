using System.Diagnostics;
using MediatR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Platform.Shared.Kernel.Diagnostics;

namespace Platform.Shared.Infrastructure.Behaviors;

/// <summary>
/// The log of every MediatR request, so a handler writes only its business lines; it runs before the validation, so a
/// request the validation refuses is logged too.
/// <list type="bullet">
/// <item>The entry at Debug; the end of a command at Information, of a query at Debug (the request log has its line).</item>
/// <item>Slower than <see cref="SlowRequestOptions.Threshold"/> — a Warning naming the request: a consumer has no request
/// log, so its slowness shows only here.</item>
/// <item>Refused through the <see cref="Result"/> it returns — a Warning naming the error codes.</item>
/// <item>A throw — a Debug line only: the request's host (the HTTP error handler, the bus, the scheduler) writes the
/// failure once, with its stack.</item>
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

    /// <inheritdoc/>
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
