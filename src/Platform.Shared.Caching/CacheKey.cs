namespace Platform.Shared.Caching;

/// <summary>
/// Builds colon-delimited cache keys so every key in a Redis instance is consistently
/// namespaced and collision-free. The convention is <c>{service}:{entity}:…</c> — the
/// first segment is normally the owning service. This helper is product-agnostic: a
/// product that shares one Redis across several products simply passes its own leading
/// segment. Services wrap this in their own type-safe key factories (e.g. an
/// <c>OrderCacheKeys</c> class) rather than composing raw strings at call sites.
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
