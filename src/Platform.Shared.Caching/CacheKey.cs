namespace Platform.Shared.Caching;

/// <summary>
/// A cache key as <c>{service}:{entity}:…</c> — its first segment the owning service, so the services sharing a Redis
/// never collide. A service wraps it in a key factory of its own (<c>OrderCacheKeys</c>) instead of writing keys at
/// call sites.
/// </summary>
public static class CacheKey
{
    /// <summary>
    /// Joins the segments with <c>:</c>, e.g. <c>Of("orders", "order", id)</c> →
    /// <c>orders:order:{id}</c>.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">With no segment.</exception>
    public static string Of(params string[] segments)
    {
        ArgumentOutOfRangeException.ThrowIfZero(segments.Length);
        return string.Join(':', segments);
    }
}
