using System.Text.Json;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Options;

namespace Platform.Shared.Bff;

/// <summary>
/// The sessions in Redis, through <see cref="IDistributedCache"/>, under <c>{application}:session:{store key}</c>. A
/// read or a write renews the sliding expiration, so an idle session ends after
/// <see cref="BffOptions.SessionSlidingExpiration"/>. A session is serialized with the platform JSON policy.
/// </summary>
public sealed class RedisSessionStore(
    IDistributedCache cache,
    IOptions<BffOptions> options,
    BffApplication application,
    JsonSerializerOptions jsonOptions) : ISessionStore
{
    private DistributedCacheEntryOptions CacheOptions => new()
    {
        SlidingExpiration = options.Value.SessionSlidingExpiration
    };

    public async Task<BffSession?> GetAsync(string storeKey, CancellationToken ct = default)
    {
        var json = await cache.GetStringAsync(Key(storeKey), ct);
        return json is null ? null : JsonSerializer.Deserialize<BffSession>(json, jsonOptions);
    }

    public async Task SaveAsync(BffSession session, CancellationToken ct = default)
    {
        var json = JsonSerializer.Serialize(session, jsonOptions);
        await cache.SetStringAsync(Key(session.StoreKey), json, CacheOptions, ct);
    }

    public async Task DeleteAsync(string storeKey, CancellationToken ct = default)
    {
        await cache.RemoveAsync(Key(storeKey), ct);
    }

    private string Key(string storeKey) => $"{application.Name}:session:{storeKey}";
}
