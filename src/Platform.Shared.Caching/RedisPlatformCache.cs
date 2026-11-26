using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Polly;
using Polly.CircuitBreaker;
using Polly.Timeout;
using StackExchange.Redis;

namespace Platform.Shared.Caching;

/// <summary>
/// <see cref="IPlatformCache"/> backed by the shared Redis connection. Values are serialized with the
/// injected platform JSON policy (the one <see cref="JsonSerializerOptions"/> registered by
/// <c>AddPlatformJson</c>), so cached shapes match every other channel.
/// <para>
/// Each entry carries the shape of the type it was written as (<see cref="CacheShape"/>): a reader of another shape —
/// a newer or older version of the service, on the same Redis while a deployment rolls — takes it as a miss and goes to
/// its source, so a changed type never reads an entry of the one before, and no version is raised by hand. An entry
/// that cannot be read is a miss too.
/// </para>
/// <para>
/// A read-through never puts back a value that a write — a removal or a set of the key — replaced while it read: every
/// write moves the key's generation on, a read notes the generation with its miss, and caches what its source answered
/// only if the generation is still the one it noted (one script, so nothing comes between the check and the write).
/// Without it, a reader that asked its source before a write committed would cache the old value after the write's
/// eviction, for the whole lifetime of the entry. The generation lives under the platform's own leading segment
/// (<see cref="GenerationKey"/>) for <see cref="GenerationLifetime"/> after the last write; the scripts touch two keys,
/// so the Redis is a single node, as the platform's is.
/// </para>
/// <para>
/// A cache never fails its caller: when Redis is down or hangs, a read is a miss (the caller goes to its source)
/// and a write or removal is skipped, each logged. Every Redis call is bounded by <see cref="OperationTimeout"/>,
/// and after repeated failures Redis is not called at all for <see cref="BreakDuration"/> — so a hung Redis does
/// not make every request wait for its timeout. A cancelled caller still gets its
/// <see cref="OperationCanceledException"/>.
/// </para>
/// </summary>
public sealed class RedisPlatformCache(
    IConnectionMultiplexer connection,
    ILogger<RedisPlatformCache> logger,
    JsonSerializerOptions serializerOptions) : IPlatformCache
{
    /// <summary>The longest a single Redis call may take before it counts as failed.</summary>
    public static readonly TimeSpan OperationTimeout = TimeSpan.FromSeconds(1);

    /// <summary>How long Redis is bypassed once it has failed repeatedly.</summary>
    public static readonly TimeSpan BreakDuration = TimeSpan.FromSeconds(10);

    /// <summary>
    /// How long a key's generation outlives the last write of the key — far longer than a read-through takes between
    /// asking its source and caching what it answered.
    /// </summary>
    public static readonly TimeSpan GenerationLifetime = TimeSpan.FromHours(1);

    // The names of a stored entry's two parts: the shape it was written in and the value.
    private const string EntryShape = "shape";
    private const string EntryValue = "value";

    // A write: the entry stored (KEYS[1], ARGV[1], for ARGV[2] ms, 0 for no expiry), the generation moved on (KEYS[2],
    // kept ARGV[3] ms).
    private const string WriteScript = """
        if tonumber(ARGV[2]) > 0 then
          redis.call('SET', KEYS[1], ARGV[1], 'PX', ARGV[2])
        else
          redis.call('SET', KEYS[1], ARGV[1])
        end
        redis.call('INCR', KEYS[2])
        redis.call('PEXPIRE', KEYS[2], ARGV[3])
        return 1
        """;

    // A removal: the entry deleted (KEYS[1]), the generation moved on (KEYS[2], kept ARGV[1] ms).
    private const string RemoveScript = """
        redis.call('DEL', KEYS[1])
        redis.call('INCR', KEYS[2])
        redis.call('PEXPIRE', KEYS[2], ARGV[1])
        return 1
        """;

    // A read-through's fill: the entry stored (KEYS[1], ARGV[2], for ARGV[3] ms, 0 for no expiry) only while the
    // generation (KEYS[2]) is still the one the read noted (ARGV[1], empty for none).
    private const string FillScript = """
        if (redis.call('GET', KEYS[2]) or '') ~= ARGV[1] then
          return 0
        end
        if tonumber(ARGV[3]) > 0 then
          redis.call('SET', KEYS[1], ARGV[2], 'PX', ARGV[3])
        else
          redis.call('SET', KEYS[1], ARGV[2])
        end
        return 1
        """;

    private readonly ResiliencePipeline _redis = new ResiliencePipelineBuilder()
        .AddCircuitBreaker(new CircuitBreakerStrategyOptions
        {
            ShouldHandle = new PredicateBuilder()
                .Handle<RedisException>()
                .Handle<TimeoutException>()
                .Handle<TimeoutRejectedException>(),
            FailureRatio = 0.5,
            MinimumThroughput = 2,
            SamplingDuration = TimeSpan.FromSeconds(10),
            BreakDuration = RedisPlatformCache.BreakDuration,
            OnOpened = args =>
            {
                CacheLog.Bypassed(logger, args.Outcome.Exception, args.BreakDuration);
                return default;
            },
            OnClosed = _ =>
            {
                CacheLog.Restored(logger);
                return default;
            }
        })
        .AddTimeout(OperationTimeout)
        .Build();

    private readonly ConcurrentDictionary<Type, string> _shapes = new();

    private IDatabase Db => connection.GetDatabase();

    public async Task<T?> GetAsync<T>(string key, CancellationToken ct = default)
    {
        var stored = await RunAsync("read", key, db => db.StringGetAsync(key), RedisValue.Null, ct);
        return FromStored<T>(key, stored);
    }

    public async Task SetAsync<T>(string key, T value, TimeSpan? ttl = null, CancellationToken ct = default)
    {
        RedisValue[] arguments = [Serialize(value), Milliseconds(ttl), Milliseconds(GenerationLifetime)];
        await RunAsync("write", key, db => RunScriptAsync(db, WriteScript, key, arguments), false, ct);
    }

    public async Task<T> GetOrSetAsync<T>(
        string key,
        Func<CancellationToken, Task<T>> factory,
        TimeSpan? ttl = null,
        CancellationToken ct = default)
        where T : class?
    {
        // One round trip: the entry, and the generation of the key this read starts from.
        var stored = await RunAsync<RedisValue[]?>(
            "read", key, async db => await db.StringGetAsync(new RedisKey[] { key, GenerationKey(key) }), null, ct);
        if (FromStored<T>(key, stored?[0] ?? RedisValue.Null) is { } cached)
        {
            return cached;
        }

        var value = await factory(ct);

        // Cached only if no write came while the source was asked; with Redis unavailable, not tried at all.
        if (value is not null && stored is not null)
        {
            var noted = stored[1].IsNull ? RedisValue.EmptyString : stored[1];
            RedisValue[] arguments = [noted, Serialize(value), Milliseconds(ttl)];
            await RunAsync("write", key, db => RunScriptAsync(db, FillScript, key, arguments), false, ct);
        }

        return value;
    }

    /// <summary>The key under which a key's generation is kept: the platform's own leading segment, never a service's.</summary>
    public static string GenerationKey(string key) => CacheKey.Of("platform", "cache-generation", key);

    private T? FromStored<T>(string key, RedisValue stored)
    {
        if (stored.IsNullOrEmpty)
        {
            CacheLog.Miss(logger, key);
            return default;
        }

        if (!TryRead(key, (string)stored!, out T? value))
        {
            return default;
        }

        CacheLog.Hit(logger, key);
        return value;
    }

    private RedisValue Serialize<T>(T value) => JsonSerializer.Serialize(new Entry<T>(ShapeOf<T>(), value), serializerOptions);

    private static long Milliseconds(TimeSpan? span) => span is { } value ? (long)value.TotalMilliseconds : 0;

    private static async Task<bool> RunScriptAsync(IDatabase db, string script, string key, RedisValue[] arguments)
    {
        await db.ScriptEvaluateAsync(script, new RedisKey[] { key, GenerationKey(key) }, arguments);
        return true;
    }

    private string ShapeOf<T>() => _shapes.GetOrAdd(typeof(T), type => CacheShape.Of(type, serializerOptions));

    /// <summary>
    /// Reads an entry written in the shape of <typeparamref name="T"/>. An entry of another shape — written by another
    /// version of the type, or before entries carried their shape — or one that cannot be read is a miss: the caller
    /// goes to its source and writes the entry anew.
    /// </summary>
    private bool TryRead<T>(string key, string payload, out T? value)
    {
        value = default;
        try
        {
            using var document = JsonDocument.Parse(payload);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty(EntryShape, out var shape)
                || shape.ValueKind != JsonValueKind.String
                || shape.GetString() != ShapeOf<T>()
                || !root.TryGetProperty(EntryValue, out var stored))
            {
                CacheLog.OtherShape(logger, key);
                return false;
            }

            value = stored.Deserialize<T>(serializerOptions);
            return true;
        }
        catch (JsonException ex)
        {
            CacheLog.Unreadable(logger, ex, key);
            return false;
        }
    }

    public async Task RemoveAsync(string key, CancellationToken ct = default)
    {
        RedisValue[] arguments = [Milliseconds(GenerationLifetime)];
        await RunAsync("removal", key, db => RunScriptAsync(db, RemoveScript, key, arguments), false, ct);
    }

    /// <summary>
    /// Runs one Redis command through the timeout and the circuit breaker; an unavailable Redis yields
    /// <paramref name="fallback"/>. StackExchange.Redis takes no cancellation token, so the wait for it is what
    /// gets cancelled.
    /// </summary>
    private async ValueTask<TResult> RunAsync<TResult>(
        string operation, string key, Func<IDatabase, Task<TResult>> command, TResult fallback, CancellationToken ct)
    {
        try
        {
            return await _redis.ExecuteAsync(async token => await command(Db).WaitAsync(token), ct);
        }
        catch (BrokenCircuitException)
        {
            // Bypassed without calling Redis; the opening of the breaker was logged once.
            CacheLog.Skipped(logger, operation, key);
            return fallback;
        }
        catch (Exception ex) when (ex is RedisException or TimeoutException or TimeoutRejectedException)
        {
            CacheLog.Failed(logger, ex, operation, key);
            return fallback;
        }
    }

    /// <summary>An entry as stored: the value and the shape of the type it was written as.</summary>
    private sealed record Entry<T>(
        [property: JsonPropertyName(EntryShape)] string Shape,
        [property: JsonPropertyName(EntryValue)] T Value);
}

/// <summary>The lines <see cref="RedisPlatformCache"/> writes.</summary>
internal static partial class CacheLog
{
    [LoggerMessage(Level = LogLevel.Warning, Message = "Redis is unavailable; the cache is bypassed for {BreakDuration}")]
    public static partial void Bypassed(ILogger logger, Exception? exception, TimeSpan breakDuration);

    [LoggerMessage(Level = LogLevel.Information, Message = "Redis answers again; the cache is back in use")]
    public static partial void Restored(ILogger logger);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Cache miss for key {CacheKey}")]
    public static partial void Miss(ILogger logger, string cacheKey);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Cache hit for key {CacheKey}")]
    public static partial void Hit(ILogger logger, string cacheKey);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Cache entry of {CacheKey} has another shape; read as a miss")]
    public static partial void OtherShape(ILogger logger, string cacheKey);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Cache entry of {CacheKey} cannot be read; read as a miss")]
    public static partial void Unreadable(ILogger logger, Exception exception, string cacheKey);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Cache {Operation} of {CacheKey} skipped: Redis is bypassed")]
    public static partial void Skipped(ILogger logger, string operation, string cacheKey);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Cache {Operation} of {CacheKey} failed; served without the cache")]
    public static partial void Failed(ILogger logger, Exception exception, string operation, string cacheKey);
}
