using System.Diagnostics;
using FluentValidation;
using MediatR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Platform.Shared.Kernel.Diagnostics;

namespace Platform.Shared.Infrastructure.Behaviors;

/// <summary>
/// Cross-cutting logging pipeline behavior: the entry, the exit and the duration of every MediatR request (Command/Query).
/// Handlers keep only business-event logs. Registered before ValidationBehavior so validation short-circuits are logged too.
/// <list type="bullet">
/// <item>The entry is Debug. The exit of a command is Information — it is what happened in the system; the exit of a query
/// is Debug — the request log already has a line for it under the same trace id.</item>
/// <item>A request slower than <see cref="SlowRequestOptions.Threshold"/> is a Warning, naming the handler (a consumer has
/// no request log, so this is where its slowness shows).</item>
/// <item>An expected rejection (validation, a domain rule) is a Warning; any other failure is an Error.</item>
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

        try
        {
            var response = await next();

            stopwatch.Stop();
            var threshold = slowRequests.Value.Threshold;
            if (stopwatch.Elapsed > threshold)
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
        catch (Exception ex) when (ex is ValidationException or DomainException)
        {
            // An expected rejection (invalid input, a broken business rule) is not a fault: the caller gets
            // a 4xx with the details, so the request timeline notes it as a warning, not an error alert.
            stopwatch.Stop();
            RequestLog.Rejected(
                logger,
                requestName,
                stopwatch.ElapsedMilliseconds,
                ex is DomainException domain ? domain.ErrorCode : "General.Validation");
            throw;
        }
        catch (Exception ex)
        {
            stopwatch.Stop();
            RequestLog.Failed(logger, ex, requestName, stopwatch.ElapsedMilliseconds);
            throw;
        }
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

    [LoggerMessage(Level = LogLevel.Warning, Message = "Rejected {RequestName} after {ElapsedMs}ms with {ErrorCode}")]
    public static partial void Rejected(ILogger logger, string requestName, long elapsedMs, string errorCode);

    [LoggerMessage(Level = LogLevel.Error, Message = "Failed {RequestName} after {ElapsedMs}ms")]
    public static partial void Failed(ILogger logger, Exception exception, string requestName, long elapsedMs);
}
