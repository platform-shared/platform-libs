using Microsoft.Extensions.Caching.StackExchangeRedis;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Platform.Shared.Kernel.Abstractions;
using Platform.Shared.Kernel.Serialization;
using StackExchange.Redis;

namespace Platform.Shared.Caching;

/// <summary>
/// DI wiring for the platform's Redis usage. Registers one shared connection reused
/// by every Redis consumer in the process (sessions, the distributed cache and any
/// other key/value use), so a service never opens Redis twice.
/// </summary>
public static class RedisCachingExtensions
{
    /// <summary>The name of Redis's connection string, under <c>ConnectionStrings</c>.</summary>
    public const string ConnectionStringName = "redis";

    /// <summary>
    /// Registers a single pooled <see cref="IConnectionMultiplexer"/>, an
    /// <see cref="Microsoft.Extensions.Caching.Distributed.IDistributedCache"/> backed
    /// by that same connection, the typed <see cref="IPlatformCache"/> helper, Redis's
    /// readiness check (<c>/ready</c>) and the recognition of a Redis connection failure as temporary (a request
    /// failing on it is answered 503). For a process that cannot serve without Redis (a BFF keeps its sessions
    /// there): a failing Redis makes it unready. The connection string is <c>ConnectionStrings:redis</c> — the name the
    /// local orchestration (Aspire) gives it too; a missing or empty one stops the start, naming the key.
    /// </summary>
    /// <exception cref="InvalidOperationException">When <c>ConnectionStrings:redis</c> is missing or empty.</exception>
    public static IServiceCollection AddPlatformRedis(this IServiceCollection services, IConfiguration configuration)
        => services.AddRedis(configuration, HealthStatus.Unhealthy);

    /// <summary>
    /// The same registration as <see cref="AddPlatformRedis"/> for a process that uses Redis only through
    /// <see cref="IPlatformCache"/>, which bypasses an unavailable Redis: a failing Redis is reported
    /// <c>Degraded</c> in <c>/ready</c> and the process stays ready — its reads go to the database meanwhile.
    /// </summary>
    /// <exception cref="InvalidOperationException">When <c>ConnectionStrings:redis</c> is missing or empty.</exception>
    public static IServiceCollection AddPlatformRedisCache(this IServiceCollection services, IConfiguration configuration)
        => services.AddRedis(configuration, HealthStatus.Degraded);

    private static IServiceCollection AddRedis(this IServiceCollection services, IConfiguration configuration, HealthStatus failureStatus)
    {
        var connectionString = configuration.GetConnectionString(ConnectionStringName);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException($"ConnectionStrings:{ConnectionStringName} is required: the Redis connection string.");
        }

        // AbortOnConnectFail=false: a brief Redis outage must not crash startup; the
        // multiplexer reconnects transparently once Redis is reachable again.
        var options = ConfigurationOptions.Parse(connectionString);
        options.AbortOnConnectFail = false;
        var multiplexer = ConnectionMultiplexer.Connect(options);

        services.AddSingleton<IConnectionMultiplexer>(multiplexer);

        // IDistributedCache rides the same multiplexer — no second connection.
        services.AddStackExchangeRedisCache(cache =>
            cache.ConnectionMultiplexerFactory = () => Task.FromResult<IConnectionMultiplexer>(multiplexer));

        // The cache serializes with the shared platform JSON policy. AddPlatformJson registers the
        // authoritative instance; this fallback keeps the cache self-sufficient if it was not called.
        services.TryAddSingleton(PlatformJson.CreateDefault());

        services.AddSingleton<IPlatformCache, RedisPlatformCache>();
        services.AddScoped<ICacheEvictionCollector, CacheEvictionCollector>();

        services.AddHealthChecks().AddCheck<RedisReadinessCheck>(RedisReadinessCheck.Name, failureStatus);
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ITransientFailureClassifier, RedisTransientFailureClassifier>());

        return services;
    }
}
