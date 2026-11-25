using System.Text.Json;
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

    private IDatabase Db => connection.GetDatabase();

    public async Task<T?> GetAsync<T>(string key, CancellationToken ct = default)
    {
        var value = await RunAsync("read", key, db => db.StringGetAsync(key), RedisValue.Null, ct);
        if (value.IsNullOrEmpty)
        {
            CacheLog.Miss(logger, key);
            return default;
        }

        CacheLog.Hit(logger, key);
        return JsonSerializer.Deserialize<T>((string)value!, serializerOptions);
    }

    public async Task SetAsync<T>(string key, T value, TimeSpan? ttl = null, CancellationToken ct = default)
    {
        var payload = JsonSerializer.Serialize(value, serializerOptions);
        await RunAsync("write", key, db => db.StringSetAsync(key, payload, ttl), false, ct);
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

    public async Task RemoveAsync(string key, CancellationToken ct = default)
        => await RunAsync("removal", key, db => db.KeyDeleteAsync(key), false, ct);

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

    [LoggerMessage(Level = LogLevel.Debug, Message = "Cache {Operation} of {CacheKey} skipped: Redis is bypassed")]
    public static partial void Skipped(ILogger logger, string operation, string cacheKey);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Cache {Operation} of {CacheKey} failed; served without the cache")]
    public static partial void Failed(ILogger logger, Exception exception, string operation, string cacheKey);
}
