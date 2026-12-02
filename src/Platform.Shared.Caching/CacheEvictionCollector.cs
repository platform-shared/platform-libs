namespace Platform.Shared.Caching;

/// <summary>
/// The collector of a service with a cache — scoped, so each command collects its own keys, each once — removing them
/// through <see cref="IPlatformCache"/> at the flush.
/// </summary>
public sealed class CacheEvictionCollector(IPlatformCache cache) : ICacheEvictionCollector
{
    private readonly HashSet<string> _keys = [];

    /// <inheritdoc/>
    public void Evict(string key) => _keys.Add(key);

    /// <inheritdoc/>
    public async Task FlushAsync(CancellationToken ct = default)
    {
        if (_keys.Count == 0)
        {
            return;
        }

        foreach (var key in _keys)
        {
            await cache.RemoveAsync(key, ct);
        }

        _keys.Clear();
    }
}
