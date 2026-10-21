namespace Platform.Shared.Caching;

/// <summary>
/// Default <see cref="ICacheEvictionCollector"/>: buffers keys for the duration of the
/// request scope and removes them from the shared cache on flush. Registered scoped so
/// each command gets its own buffer.
/// </summary>
public sealed class CacheEvictionCollector(IPlatformCache cache) : ICacheEvictionCollector
{
    private readonly HashSet<string> _keys = [];

    public void Evict(string key) => _keys.Add(key);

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
