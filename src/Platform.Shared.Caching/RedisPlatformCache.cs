using System.Text.Json;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace Platform.Shared.Caching;

/// <summary>
/// <see cref="IPlatformCache"/> backed by the shared Redis connection. Values are serialized with the
/// injected platform JSON policy (the one <see cref="JsonSerializerOptions"/> registered by
/// <c>AddPlatformJson</c>), so cached shapes match every other channel. StackExchange.Redis drives
/// cancellation through its own connection timeouts, so the <see cref="CancellationToken"/> is honoured
/// on entry only.
/// </summary>
public sealed class RedisPlatformCache(
    IConnectionMultiplexer connection,
    ILogger<RedisPlatformCache> logger,
    JsonSerializerOptions serializerOptions) : IPlatformCache
{
    private IDatabase Db => connection.GetDatabase();

    public async Task<T?> GetAsync<T>(string key, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var value = await Db.StringGetAsync(key);
        if (value.IsNullOrEmpty)
        {
            logger.LogDebug("Cache miss for key {CacheKey}", key);
            return default;
        }

        logger.LogDebug("Cache hit for key {CacheKey}", key);
        return JsonSerializer.Deserialize<T>((string)value!, serializerOptions);
    }

    public Task SetAsync<T>(string key, T value, TimeSpan? ttl = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var payload = JsonSerializer.Serialize(value, serializerOptions);
        return Db.StringSetAsync(key, payload, ttl);
    }

    public async Task<T> GetOrSetAsync<T>(
        string key,
        Func<CancellationToken, Task<T>> factory,
        TimeSpan? ttl = null,
        CancellationToken ct = default)
    {
        var cached = await GetAsync<T>(key, ct);
        if (cached is not null)
        {
            return cached;
        }

        var value = await factory(ct);
        await SetAsync(key, value, ttl, ct);
        return value;
    }

    public Task RemoveAsync(string key, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Db.KeyDeleteAsync(key);
    }
}
