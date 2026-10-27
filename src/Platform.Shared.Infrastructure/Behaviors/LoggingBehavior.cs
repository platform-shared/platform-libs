using FluentValidation;
using MediatR;
using Microsoft.Extensions.Logging;

namespace Platform.Shared.Infrastructure.Behaviors;

/// <summary>
/// Cross-cutting logging pipeline behavior: logs entry, exit and elapsed duration
/// of every MediatR request (Command/Query). Handlers keep only business-event logs.
/// Registered before ValidationBehavior so validation short-circuits are logged too. An expected
/// rejection (validation, a domain rule) is a Warning; any other failure is an Error.
/// </summary>
public sealed class LoggingBehavior<TRequest, TResponse>(
    ILogger<LoggingBehavior<TRequest, TResponse>> logger)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
{
    public async Task<TResponse> Handle(
        TRequest request,
        RequestHandlerDelegate<TResponse> next,
        CancellationToken ct)
    {
        var requestName = typeof(TRequest).Name;

        logger.LogInformation("Handling {RequestName}", requestName);

        var stopwatch = System.Diagnostics.Stopwatch.StartNew();

        try
        {
            var response = await next();

            stopwatch.Stop();
            logger.LogInformation(
                "Handled {RequestName} in {ElapsedMs}ms",
                requestName,
                stopwatch.ElapsedMilliseconds);

            return response;
        }
        catch (Exception ex) when (ex is ValidationException or DomainException)
        {
            // An expected rejection (invalid input, a broken business rule) is not a fault: the caller gets
            // a 4xx with the details, so the request timeline notes it as a warning, not an error alert.
            stopwatch.Stop();
            logger.LogWarning(
                "Rejected {RequestName} after {ElapsedMs}ms with {ErrorCode}",
                requestName,
                stopwatch.ElapsedMilliseconds,
                ex is DomainException domain ? domain.ErrorCode : "General.Validation");
            throw;
        }
        catch (Exception ex)
        {
            stopwatch.Stop();
            logger.LogError(
                ex,
                "Failed {RequestName} after {ElapsedMs}ms",
                requestName,
                stopwatch.ElapsedMilliseconds);
            throw;
        }
    }
}
