using System.Diagnostics;
using FluentAssertions;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NUnit.Framework;
using Platform.Shared.Caching;
using Platform.Shared.Kernel.Serialization;
using Platform.Shared.Testing;
using StackExchange.Redis;
using Testcontainers.Redis;

namespace Platform.Shared.IntegrationTests;

/// <summary>
/// Verifies the shared Redis caching module against a real Redis container: the
/// <see cref="IPlatformCache"/> read-through behaviour, its bypass of a Redis that is down or hangs, and the
/// <c>AddPlatformRedis</c> DI wiring (one shared connection serving IConnectionMultiplexer, IDistributedCache
/// and IPlatformCache; Redis required or only a cache in readiness).
/// </summary>
[TestFixture]
public sealed class PlatformCacheTests
{
    private static string Conn => IntegrationTestFixture.RedisConnectionString;

    private sealed record Payload(Guid Id, string Name);

    private static IPlatformCache NewCache() => NewCache(ConnectionMultiplexer.Connect(Conn));

    private static IPlatformCache NewCache(IConnectionMultiplexer connection)
        => new RedisPlatformCache(connection, NullLogger<RedisPlatformCache>.Instance, PlatformJson.CreateDefault());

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
    public async Task GetOrSet_WhenTheSourceFindsNothing_ShouldCacheNothing()
    {
        TestLog.Arrange("an empty key and a source that finds nothing");
        var cache = NewCache();
        var key = $"goset-none:{Guid.NewGuid():N}";
        var calls = 0;
        Task<Payload?> FindsNothing(CancellationToken _)
        {
            calls++;
            return Task.FromResult<Payload?>(null);
        }

        TestLog.Act("GetOrSet twice on the same key");
        var first = await cache.GetOrSetAsync(key, FindsNothing);
        var second = await cache.GetOrSetAsync(key, FindsNothing);

        TestLog.Assert("nothing found, the source asked each time, nothing written under the key");
        first.Should().BeNull();
        second.Should().BeNull();
        calls.Should().Be(2);
        (await ConnectionMultiplexer.Connect(Conn).GetDatabase().KeyExistsAsync(key)).Should().BeFalse();
    }

    [Test]
    public async Task GetOrSet_AReadThatAWriteEvictedMidway_ShouldNotPutItsOldValueBack()
    {
        TestLog.Arrange("a reader that has read the old value from its source and not yet cached it");
        var cache = NewCache();
        var key = $"race-evict:{Guid.NewGuid():N}";
        var (reading, read, release) = ReadBlockedMidway(cache, key, "old");
        await read;

        TestLog.Act("a write commits and evicts the key; then the reader goes on");
        await cache.RemoveAsync(key);
        release.SetResult();
        var served = await reading;

        TestLog.Assert("the reader is served what it read, but the cache keeps none of it: the next read goes to the source");
        served.Name.Should().Be("old");
        (await cache.GetAsync<Payload>(key)).Should().BeNull("an entry read before a write must not outlive the write");
    }

    [Test]
    public async Task GetOrSet_AReadThatAWriteOverwroteMidway_ShouldLeaveTheWritersValue()
    {
        TestLog.Arrange("a reader that has read the old value from its source and not yet cached it");
        var cache = NewCache();
        var key = $"race-write:{Guid.NewGuid():N}";
        var (reading, read, release) = ReadBlockedMidway(cache, key, "old");
        await read;

        TestLog.Act("a writer stores the new value; then the reader goes on");
        await cache.SetAsync(key, new Payload(Guid.CreateVersion7(), "new"));
        release.SetResult();
        await reading;

        TestLog.Assert("the writer's value stays");
        (await cache.GetAsync<Payload>(key))!.Name.Should().Be("new");
    }

    /// <summary>
    /// Starts a read-through whose source answers <paramref name="name"/> once released: <c>read</c> completes when the
    /// source has been asked, the read goes on when <c>release</c> is set.
    /// </summary>
    private static (Task<Payload> Reading, Task Read, TaskCompletionSource Release) ReadBlockedMidway(
        IPlatformCache cache, string key, string name)
    {
        var read = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reading = cache.GetOrSetAsync(key, async _ =>
        {
            read.SetResult();
            await release.Task;
            return new Payload(Guid.CreateVersion7(), name);
        });

        return (reading, read.Task, release);
    }

    [Test]
    public async Task AnEntry_ShouldBeReadByAnotherInstance_OfTheSameShape()
    {
        var key = $"shape-same:{Guid.NewGuid():N}";
        var value = new Payload(Guid.CreateVersion7(), "grace");
        await NewCache().SetAsync(key, value);

        (await NewCache().GetAsync<Payload>(key)).Should().Be(value);
    }

    [Test]
    public async Task AnEntryWrittenWithAnotherField_ShouldBeAMissForItsNewShape()
    {
        var cache = NewCache();
        var key = $"shape-field:{Guid.NewGuid():N}";
        await cache.SetAsync(key, new Payload(Guid.CreateVersion7(), "heidi"));

        (await cache.GetAsync<PayloadWithLevel>(key)).Should().BeNull();
    }

    [Test]
    public async Task AnEntryWhoseNestedTypeChanged_ShouldBeAMiss()
    {
        var cache = NewCache();
        var key = $"shape-nested:{Guid.NewGuid():N}";
        await cache.SetAsync(key, new Order(Guid.CreateVersion7(), [new Line("ivan")]));

        (await cache.GetAsync<OrderWithRankedLines>(key)).Should().BeNull();
    }

    [Test]
    public async Task AnEntryWhoseEnumMembersChanged_ShouldBeAMiss()
    {
        var cache = NewCache();
        var key = $"shape-enum:{Guid.NewGuid():N}";
        await cache.SetAsync(key, new Painted(Colour.Red));

        (await cache.GetAsync<RepaintedWith>(key)).Should().BeNull();
    }

    [TestCase("not json")]
    [TestCase("[1, 2]")]
    [TestCase("{\"id\": \"0197d6b4-1a2b-7c3d-8e4f-001122334455\", \"name\": \"written before shapes\"}")]
    public async Task AnEntryThatCannotBeReadInItsShape_ShouldBeAMiss_NeverAFailure(string stored)
    {
        var key = $"shape-unreadable:{Guid.NewGuid():N}";
        await ConnectionMultiplexer.Connect(Conn).GetDatabase().StringSetAsync(key, stored);

        var read = async () => await NewCache().GetAsync<Payload>(key);

        (await read.Should().NotThrowAsync()).Subject.Should().BeNull();
    }

    private sealed record PayloadWithLevel(Guid Id, string Name, int Level);

    private sealed record Line(string Name);

    private sealed record Order(Guid Id, List<Line> Lines);

    private sealed record RankedLine(string Name, int Rank);

    private sealed record OrderWithRankedLines(Guid Id, List<RankedLine> Lines);

    private enum Colour { Red, Green }

    private enum Recoloured { Red, Blue }

    private sealed record Painted(Colour Colour);

    private sealed record RepaintedWith(Recoloured Colour);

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
    public async Task RedisDown_ShouldNeverFailTheCaller()
    {
        TestLog.Arrange("a cache whose Redis refuses connections");
        using var connection = await ConnectionMultiplexer.ConnectAsync("127.0.0.1:1,abortConnect=false,connectTimeout=500");
        var cache = NewCache(connection);
        var key = $"down:{Guid.NewGuid():N}";

        TestLog.Act("read, read through, write and remove");
        var read = await cache.GetAsync<Payload>(key);
        var served = await cache.GetOrSetAsync(key, _ => Task.FromResult(new Payload(Guid.CreateVersion7(), "from the source")));
        var write = async () => await cache.SetAsync(key, new Payload(Guid.CreateVersion7(), "erin"));
        var remove = async () => await cache.RemoveAsync(key);

        TestLog.Assert("a miss, the source's value, and no exception anywhere");
        read.Should().BeNull();
        served.Name.Should().Be("from the source");
        await write.Should().NotThrowAsync();
        await remove.Should().NotThrowAsync();
    }

    [Test]
    public async Task RedisHanging_ShouldBeBypassed_WithinTheTimeout_ThenWithoutWaiting_UntilItIsBack()
    {
        TestLog.Arrange("a cache over a Redis of its own holding a value; then Redis stops answering");
        await using var redis = new RedisBuilder(TestImages.Redis).Build();
        await redis.StartAsync();
        using var connection = await ConnectionMultiplexer.ConnectAsync(redis.GetConnectionString());
        var cache = NewCache(connection);
        var key = $"hang:{Guid.NewGuid():N}";
        await cache.SetAsync(key, new Payload(Guid.CreateVersion7(), "frank"));
        await redis.PauseAsync();

        TestLog.Act("read while it hangs: twice into the timeout, then once more");
        var waited = Stopwatch.StartNew();
        var first = await cache.GetAsync<Payload>(key);
        var second = await cache.GetAsync<Payload>(key);
        waited.Stop();
        var bypassed = Stopwatch.StartNew();
        var third = await cache.GetAsync<Payload>(key);
        bypassed.Stop();

        TestLog.Assert("misses; the first reads bounded by the timeout, the next one not calling Redis at all");
        new[] { first, second, third }.Should().OnlyContain(value => value == null);
        waited.Elapsed.Should().BeLessThan(RedisPlatformCache.OperationTimeout * 4, "each call is cut off by the timeout");
        bypassed.Elapsed.Should().BeLessThan(TimeSpan.FromMilliseconds(200), "repeated failures open the breaker");

        TestLog.Act("Redis answers again");
        await redis.UnpauseAsync();

        TestLog.Assert("the cache serves the value again once the bypass ends");
        (await Eventually.TrueAsync(async () => await cache.GetAsync<Payload>(key) is not null, RedisPlatformCache.BreakDuration * 3))
            .Should().BeTrue("the breaker closes when Redis answers");
    }

    [TestCase(false, HealthStatus.Unhealthy)]
    [TestCase(true, HealthStatus.Degraded)]
    public void Readiness_ShouldTreatRedis_AsRequired_OrAsACacheOnly(bool cacheOnly, HealthStatus failureStatus)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:redis"] = Conn })
            .Build();
        var services = new ServiceCollection();
        _ = cacheOnly ? services.AddPlatformRedisCache(configuration) : services.AddPlatformRedis(configuration);
        using var provider = services.BuildServiceProvider();

        var registration = provider.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value.Registrations
            .Single(r => r.Name == RedisReadinessCheck.Name);

        registration.FailureStatus.Should().Be(failureStatus);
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
