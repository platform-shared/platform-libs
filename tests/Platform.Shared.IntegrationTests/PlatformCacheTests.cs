using FluentAssertions;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using Platform.Shared.Caching;
using Platform.Shared.Kernel.Serialization;
using Platform.Shared.Testing;
using StackExchange.Redis;

namespace Platform.Shared.IntegrationTests;

/// <summary>
/// Verifies the shared Redis caching module against a real Redis container: the
/// <see cref="IPlatformCache"/> read-through behaviour and the <c>AddPlatformRedis</c>
/// DI wiring (one shared connection serving IConnectionMultiplexer, IDistributedCache
/// and IPlatformCache).
/// </summary>
[TestFixture]
public sealed class PlatformCacheTests
{
    private static string Conn => IntegrationTestFixture.RedisConnectionString;

    private sealed record Payload(Guid Id, string Name);

    private static IPlatformCache NewCache()
        => new RedisPlatformCache(
            ConnectionMultiplexer.Connect(Conn),
            NullLogger<RedisPlatformCache>.Instance,
            PlatformJson.CreateDefault());

    [Test]
    public async Task Get_missing_key_returns_default()
    {
        var cache = NewCache();

        (await cache.GetAsync<Payload>($"missing:{Guid.NewGuid():N}")).Should().BeNull();
    }

    [Test]
    public async Task Set_then_Get_round_trips_the_value()
    {
        var cache = NewCache();
        var key = $"payload:{Guid.NewGuid():N}";
        var value = new Payload(Guid.CreateVersion7(), "alice");

        await cache.SetAsync(key, value);

        (await cache.GetAsync<Payload>(key)).Should().Be(value);
    }

    [Test]
    public async Task GetOrSet_invokes_factory_once_then_serves_from_cache()
    {
        TestLog.Arrange("an empty key and a factory that counts its calls");
        var cache = NewCache();
        var key = $"goset:{Guid.NewGuid():N}";
        var calls = 0;

        TestLog.Act("GetOrSet twice on the same key");
        var first = await cache.GetOrSetAsync(key, _ =>
        {
            calls++;
            return Task.FromResult(new Payload(Guid.CreateVersion7(), "bob"));
        });

        var second = await cache.GetOrSetAsync(key, _ =>
        {
            calls++;
            return Task.FromResult(new Payload(Guid.CreateVersion7(), "SHOULD-NOT-RUN"));
        });

        TestLog.Assert("the factory ran once; the second call is served from the cache");
        calls.Should().Be(1);
        second.Should().Be(first);
    }

    [Test]
    public async Task Remove_deletes_the_key()
    {
        var cache = NewCache();
        var key = $"remove:{Guid.NewGuid():N}";
        await cache.SetAsync(key, new Payload(Guid.CreateVersion7(), "carol"));

        await cache.RemoveAsync(key);

        (await cache.GetAsync<Payload>(key)).Should().BeNull();
    }

    [Test]
    public async Task Set_with_ttl_expires_the_value()
    {
        TestLog.Arrange("a value set with a 300 ms TTL, readable at once");
        var cache = NewCache();
        var key = $"ttl:{Guid.NewGuid():N}";

        await cache.SetAsync(key, new Payload(Guid.CreateVersion7(), "dave"), TimeSpan.FromMilliseconds(300));
        (await cache.GetAsync<Payload>(key)).Should().NotBeNull();

        TestLog.Act("wait past the TTL");
        await Task.Delay(700);

        TestLog.Assert("the value is gone");
        (await cache.GetAsync<Payload>(key)).Should().BeNull();
    }

    [Test]
    public async Task EvictionCollector_flush_removes_collected_keys()
    {
        TestLog.Arrange("two cached keys");
        var cache = NewCache();
        var collector = new CacheEvictionCollector(cache);
        var keyA = $"evict:{Guid.NewGuid():N}";
        var keyB = $"evict:{Guid.NewGuid():N}";
        await cache.SetAsync(keyA, new Payload(Guid.CreateVersion7(), "a"));
        await cache.SetAsync(keyB, new Payload(Guid.CreateVersion7(), "b"));

        TestLog.Act("collect both for eviction, then flush (as after a commit)");
        collector.Evict(keyA);
        collector.Evict(keyB);
        await collector.FlushAsync();

        TestLog.Assert("both keys are gone");
        (await cache.GetAsync<Payload>(keyA)).Should().BeNull();
        (await cache.GetAsync<Payload>(keyB)).Should().BeNull();
    }

    [Test]
    public async Task EvictionCollector_flush_with_no_keys_is_a_noop()
    {
        var collector = new CacheEvictionCollector(NewCache());

        var act = async () => await collector.FlushAsync();

        await act.Should().NotThrowAsync();
    }

    [Test]
    public void AddPlatformRedis_registers_a_single_shared_connection()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:redis"] = Conn
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging(); // a real host always registers logging; RedisPlatformCache depends on ILogger<T>
        services.AddPlatformRedis(configuration);
        using var provider = services.BuildServiceProvider();

        provider.GetService<IConnectionMultiplexer>().Should().NotBeNull();
        provider.GetService<IDistributedCache>().Should().NotBeNull();
        provider.GetService<IPlatformCache>().Should().NotBeNull();

        // The multiplexer is a singleton reused across resolutions (no second connection).
        provider.GetRequiredService<IConnectionMultiplexer>()
            .Should().BeSameAs(provider.GetRequiredService<IConnectionMultiplexer>());
    }
}
