using MediatR;
using Microsoft.Extensions.Logging;
using Platform.Shared.Caching;
using Platform.Shared.Kernel.Abstractions;

namespace Platform.Shared.Infrastructure.Behaviors;

/// <summary>
/// Flushes the cache-eviction keys a command collected, once it has committed.
/// Registered OUTSIDE <see cref="SaveChangesBehavior{TRequest,TResponse}"/> so this
/// post-handler step runs after SaveChanges — evicting before the commit would let a
/// concurrent reader re-cache the stale, pre-commit value. Constrained to
/// <see cref="ICommand{TResponse}"/> so queries never flush.
/// Flushing is best-effort: a Redis blip must not fail a command that already committed
/// (the stale entry expires by TTL regardless), so flush failures are logged, not thrown.
/// </summary>
public sealed class CacheInvalidationBehavior<TRequest, TResponse>(
    ICacheEvictionCollector collector,
    ILogger<CacheInvalidationBehavior<TRequest, TResponse>> logger)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : ICommand<TResponse>
{
    public async Task<TResponse> Handle(
        TRequest request,
        RequestHandlerDelegate<TResponse> next,
        CancellationToken ct)
    {
        var response = await next();

        try
        {
            await collector.FlushAsync(ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(
                ex,
                "Cache eviction failed after {RequestName}; affected entries will expire by TTL",
                typeof(TRequest).Name);
        }

        return response;
    }
}
