namespace Platform.Shared.Caching;

/// <summary>
/// Scoped collector of cache keys to evict after the current command commits.
/// Command handlers call <see cref="Evict"/>; the keys are flushed once, after a
/// successful SaveChanges, by the cache-invalidation pipeline behavior. Evicting
/// before commit would let a concurrent reader re-cache the stale, pre-commit value.
/// </summary>
public interface ICacheEvictionCollector
{
    /// <summary>Marks a cache key for eviction after the command commits.</summary>
    void Evict(string key);

    /// <summary>Removes all collected keys from the cache and clears the buffer.</summary>
    Task FlushAsync(CancellationToken ct = default);
}
