namespace Platform.Shared.Caching;

/// <summary>
/// Builds namespaced cache keys with the platform convention
/// <c>platform:&lt;segment&gt;:&lt;segment&gt;…</c> (colon-delimited). Every key in the shared
/// Redis is rooted under <see cref="Root"/>, so keys are collision-free across services
/// and greppable in redis-cli. Services wrap this in their own type-safe key factories
/// (e.g. a <c>OrderCacheKeys</c> class) rather than composing raw strings at call sites.
/// </summary>
public static class CacheKey
{
    /// <summary>Platform root namespace prefixed to every cache key in the shared Redis.</summary>
    public const string Root = "platform";

    /// <summary>
    /// Joins the segments under the platform root, e.g.
    /// <c>Of("orders", "order", id)</c> → <c>platform:orders:order:{id}</c>.
    /// </summary>
    public static string Of(params string[] segments)
    {
        ArgumentOutOfRangeException.ThrowIfZero(segments.Length);
        return $"{Root}:{string.Join(':', segments)}";
    }
}
