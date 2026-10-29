namespace Platform.Shared.Caching;

/// <summary>
/// Typed convenience over the shared Redis connection for the common read-through
/// caching pattern: JSON-serialized values stored under a key with an optional TTL.
/// For anything beyond simple key/value caching (sorted sets, counters, pub/sub),
/// inject <see cref="StackExchange.Redis.IConnectionMultiplexer"/> directly.
/// The cache is best effort: while Redis is unavailable a read is a miss and a write or removal is skipped
/// (logged) — a caller never fails because of the cache, it goes to its source.
/// </summary>
public interface IPlatformCache
{
    /// <summary>Returns the cached value, or <c>default</c> when the key is absent.</summary>
    Task<T?> GetAsync<T>(string key, CancellationToken ct = default);

    /// <summary>Stores a value under the key, optionally expiring it after <paramref name="ttl"/>.</summary>
    Task SetAsync<T>(string key, T value, TimeSpan? ttl = null, CancellationToken ct = default);

    /// <summary>
    /// Returns the cached value, or invokes <paramref name="factory"/>, caches its
    /// result under the key (with <paramref name="ttl"/>), and returns it.
    /// </summary>
    Task<T> GetOrSetAsync<T>(
        string key,
        Func<CancellationToken, Task<T>> factory,
        TimeSpan? ttl = null,
        CancellationToken ct = default);

    /// <summary>Removes the key if present (no-op otherwise).</summary>
    Task RemoveAsync(string key, CancellationToken ct = default);
}
