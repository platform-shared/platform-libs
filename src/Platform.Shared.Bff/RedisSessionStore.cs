using System.Text.Json;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace Platform.Shared.Bff;

/// <summary>
/// The sessions in Redis under <c>{application}:sessions:{store key}</c>, each also named in its account's index,
/// <c>{application}:account:{account}:sessions</c>, so an account's sessions can be ended together. A sign-in and a
/// person's use set a session's expiry to the sliding span, never past its cap; the index's to the full sliding span, so it
/// outlives every session it names. A read and a refresh renew nothing. A session is serialized with the platform JSON
/// policy. A session and its index change together (a transaction, a script), and a refresh replaces a session only while
/// it still exists.
/// </summary>
public sealed class RedisSessionStore(
    IConnectionMultiplexer redis,
    IOptions<BffOptions> options,
    BffApplication application,
    JsonSerializerOptions jsonOptions,
    TimeProvider clock) : ISessionStore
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

    private TimeSpan Sliding => options.Value.SessionSlidingExpiration;

    private string SessionPrefix => $"{application.Name}:sessions:";

    /// <inheritdoc/>
    public async Task<BffSession?> GetAsync(string storeKey, CancellationToken ct = default)
    {
        var json = await redis.GetDatabase().StringGetAsync(SessionPrefix + storeKey);
        if (json.IsNull)
        {
            return null;
        }

        // Its key's expiry never passes the cap; the clock is asked all the same, as the cap is counted by it.
        var session = JsonSerializer.Deserialize<BffSession>(json.ToString(), jsonOptions)!;
        return LifetimeOf(session) is null ? null : session;
    }

    /// <inheritdoc/>
    public async Task<bool> RenewAsync(BffSession session, CancellationToken ct = default)
    {
        if (LifetimeOf(session) is not { } lifetime)
        {
            return false;
        }

        var database = redis.GetDatabase();
        var renewed = await database.KeyExpireAsync(SessionPrefix + session.StoreKey, lifetime);
        await database.KeyExpireAsync(AccountKey(session.UserId), Sliding, CommandFlags.FireAndForget);
        return renewed;
    }

    /// <inheritdoc/>
    public async Task SaveAsync(BffSession session, CancellationToken ct = default)
    {
        var transaction = redis.GetDatabase().CreateTransaction();
        var lifetime = LifetimeOf(session) ?? throw new InvalidOperationException($"The session {session.SessionId} is past its cap already.");
        var written = transaction.StringSetAsync(SessionPrefix + session.StoreKey, Serialize(session), lifetime);
        var indexed = transaction.SetAddAsync(AccountKey(session.UserId), session.StoreKey);
        var renewed = transaction.KeyExpireAsync(AccountKey(session.UserId), Sliding);
        await transaction.ExecuteAsync();
        await Task.WhenAll(written, indexed, renewed);
    }

    /// <inheritdoc/>
    public async Task<bool> ReplaceAsync(BffSession session, CancellationToken ct = default) =>
        await redis.GetDatabase().StringSetAsync(
            SessionPrefix + session.StoreKey, Serialize(session), expiry: null, keepTtl: true, when: When.Exists);

    /// <inheritdoc/>
    public async Task DeleteAsync(BffSession session, CancellationToken ct = default)
    {
        var transaction = redis.GetDatabase().CreateTransaction();
        var deleted = transaction.KeyDeleteAsync(SessionPrefix + session.StoreKey);
        var unindexed = transaction.SetRemoveAsync(AccountKey(session.UserId), session.StoreKey);
        await transaction.ExecuteAsync();
        await Task.WhenAll(deleted, unindexed);
    }

    /// <inheritdoc/>
    public async Task<int> DeleteAccountSessionsAsync(string accountId, CancellationToken ct = default)
    {
        var deleted = await redis.GetDatabase().ScriptEvaluateAsync(
            DeleteAccountSessionsScript, [AccountKey(accountId)], [SessionPrefix]);
        return (int)deleted;
    }

    private string AccountKey(string accountId) => $"{application.Name}:account:{accountId}:sessions";

    /// <summary>How long a session may live from now: the sliding span, cut at its cap; null once past the cap.</summary>
    private TimeSpan? LifetimeOf(BffSession session)
    {
        if (options.Value.SessionAbsoluteExpiration is not { } cap)
        {
            return Sliding;
        }

        var left = session.SignedInAtUtc + cap - clock.GetUtcNow();
        return left <= TimeSpan.Zero ? null : left < Sliding ? left : Sliding;
    }

    private string Serialize(BffSession session) => JsonSerializer.Serialize(session, jsonOptions);
}
