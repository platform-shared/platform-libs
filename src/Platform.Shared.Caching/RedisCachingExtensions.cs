using Microsoft.Extensions.Caching.StackExchangeRedis;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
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
    /// <summary>
    /// Registers a single pooled <see cref="IConnectionMultiplexer"/>, an
    /// <see cref="Microsoft.Extensions.Caching.Distributed.IDistributedCache"/> backed
    /// by that same connection, the typed <see cref="IPlatformCache"/> helper and Redis's
    /// readiness check (<c>/ready</c>). The
    /// connection string is read from <c>ConnectionStrings:redis</c>, falling back to
    /// <c>Redis:ConnectionString</c>.
    /// </summary>
    public static IServiceCollection AddPlatformRedis(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("redis")
            ?? configuration["Redis:ConnectionString"]
            ?? throw new InvalidOperationException(
                "Redis connection string is required (ConnectionStrings:redis or Redis:ConnectionString).");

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

        services.AddHealthChecks().AddCheck<RedisReadinessCheck>(RedisReadinessCheck.Name);

        return services;
    }
}
