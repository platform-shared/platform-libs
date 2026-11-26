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
    /// <summary>
    /// Returns the cached value, or <c>default</c> when the key is absent or holds an entry written in another shape of
    /// the type (another version of it) or one that cannot be read.
    /// </summary>
    Task<T?> GetAsync<T>(string key, CancellationToken ct = default);

    /// <summary>
    /// Stores a value under the key, with the shape of <typeparamref name="T"/>, optionally expiring it after
    /// <paramref name="ttl"/> — a write: a read-through that began before it does not put its own value back.
    /// </summary>
    Task SetAsync<T>(string key, T value, TimeSpan? ttl = null, CancellationToken ct = default);

    /// <summary>
    /// Returns the cached value, or invokes <paramref name="factory"/>, caches its result under the key (with
    /// <paramref name="ttl"/>) and returns it. Where the source may find nothing, <typeparamref name="T"/> is nullable:
    /// a <c>null</c> from the factory is returned and never cached, so what appears in the source later is seen at once.
    /// A write of the key (<see cref="SetAsync{T}"/>, <see cref="RemoveAsync"/>) while the factory ran leaves the result
    /// returned but not cached: what the source answered before the write never outlives it.
    /// </summary>
    Task<T> GetOrSetAsync<T>(
        string key,
        Func<CancellationToken, Task<T>> factory,
        TimeSpan? ttl = null,
        CancellationToken ct = default)
        where T : class?;

    /// <summary>
    /// Removes the key if present — a write: a read-through that began before it does not put its value back.
    /// </summary>
    Task RemoveAsync(string key, CancellationToken ct = default);
}
