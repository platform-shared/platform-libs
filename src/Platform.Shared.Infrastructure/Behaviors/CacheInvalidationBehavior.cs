using MediatR;
using Microsoft.Extensions.Logging;
using Platform.Shared.Caching;

namespace Platform.Shared.Infrastructure.Behaviors;

/// <summary>
/// Evicts the cache entries a command collected (<see cref="ICacheEvictionCollector"/>) once it has committed: it runs
/// outside <see cref="SaveChangesBehavior{TRequest,TResponse}"/>, since an eviction before the commit would let a reader
/// cache the old value again. Commands only; a service without a cache has no collector, and the step does nothing. A
/// failed eviction is logged, not thrown — the command has committed, and the entry expires by its lifetime.
/// </summary>
public sealed class CacheInvalidationBehavior<TRequest, TResponse>(
    IEnumerable<ICacheEvictionCollector> collectors,
    ILogger<CacheInvalidationBehavior<TRequest, TResponse>> logger)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : ICommand<TResponse>
{
    /// <inheritdoc/>
    public async Task<TResponse> Handle(
        TRequest request,
        RequestHandlerDelegate<TResponse> next,
        CancellationToken ct)
    {
        var response = await next();

        foreach (var collector in collectors)
        {
            try
            {
                await collector.FlushAsync(ct);
            }
            catch (Exception ex)
            {
                EvictionLog.Failed(logger, ex, typeof(TRequest).Name);
            }
        }

        return response;
    }
}

internal static partial class EvictionLog
{
    [LoggerMessage(Level = LogLevel.Warning, Message = "Cache eviction failed after {RequestName}; affected entries will expire by TTL")]
    public static partial void Failed(ILogger logger, Exception exception, string requestName);
}
