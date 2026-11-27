using System.Text.Json;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace Platform.Shared.Bff;

/// <summary>
/// The sessions in Redis under <c>{application}:sessions:{store key}</c>, each also named in its account's index,
/// <c>{application}:account:{account}:sessions</c>, so an account's sessions can be ended together. A read or a write
/// renews the sliding expiration — the session's, and its index's to the same span, so the index lives as long as the
/// account's newest session. A session is serialized with the platform JSON policy. A session and its index change
/// together (a transaction, a script), and a refresh replaces a session only while it still exists.
/// </summary>
public sealed class RedisSessionStore(
    IConnectionMultiplexer redis,
    IOptions<BffOptions> options,
    BffApplication application,
    JsonSerializerOptions jsonOptions) : ISessionStore
{
    // Every session an index names, then the index — in one script, so a session indexed meanwhile is either among them
    // or indexed after it: none is left behind outside an index.
    private const string DeleteAccountSessionsScript = """
        local keys = redis.call('SMEMBERS', KEYS[1])
        for _, key in ipairs(keys) do
            redis.call('DEL', ARGV[1] .. key)
        end
        redis.call('DEL', KEYS[1])
        return #keys
        """;

    private TimeSpan Lifetime => options.Value.SessionSlidingExpiration;

    private string SessionPrefix => $"{application.Name}:sessions:";

    public async Task<BffSession?> GetAsync(string storeKey, CancellationToken ct = default)
    {
        var database = redis.GetDatabase();
        var json = await database.StringGetSetExpiryAsync(SessionPrefix + storeKey, Lifetime);
        if (json.IsNull)
        {
            return null;
        }

        var session = JsonSerializer.Deserialize<BffSession>(json.ToString(), jsonOptions)!;
        await database.KeyExpireAsync(AccountKey(session.UserId), Lifetime, CommandFlags.FireAndForget);
        return session;
    }

    public async Task SaveAsync(BffSession session, CancellationToken ct = default)
    {
        var transaction = redis.GetDatabase().CreateTransaction();
        var written = transaction.StringSetAsync(SessionPrefix + session.StoreKey, Serialize(session), Lifetime);
        var indexed = transaction.SetAddAsync(AccountKey(session.UserId), session.StoreKey);
        var renewed = transaction.KeyExpireAsync(AccountKey(session.UserId), Lifetime);
        await transaction.ExecuteAsync();
        await Task.WhenAll(written, indexed, renewed);
    }

    public async Task<bool> ReplaceAsync(BffSession session, CancellationToken ct = default)
    {
        var database = redis.GetDatabase();
        var replaced = await database.StringSetAsync(
            SessionPrefix + session.StoreKey, Serialize(session), Lifetime, when: When.Exists);
        if (replaced)
        {
            await database.KeyExpireAsync(AccountKey(session.UserId), Lifetime, CommandFlags.FireAndForget);
        }

        return replaced;
    }

    public async Task DeleteAsync(BffSession session, CancellationToken ct = default)
    {
        var transaction = redis.GetDatabase().CreateTransaction();
        var deleted = transaction.KeyDeleteAsync(SessionPrefix + session.StoreKey);
        var unindexed = transaction.SetRemoveAsync(AccountKey(session.UserId), session.StoreKey);
        await transaction.ExecuteAsync();
        await Task.WhenAll(deleted, unindexed);
    }

    public async Task<int> DeleteAccountSessionsAsync(string accountId, CancellationToken ct = default)
    {
        var deleted = await redis.GetDatabase().ScriptEvaluateAsync(
            DeleteAccountSessionsScript, [AccountKey(accountId)], [SessionPrefix]);
        return (int)deleted;
    }

    private string AccountKey(string accountId) => $"{application.Name}:account:{accountId}:sessions";

    private string Serialize(BffSession session) => JsonSerializer.Serialize(session, jsonOptions);
}
