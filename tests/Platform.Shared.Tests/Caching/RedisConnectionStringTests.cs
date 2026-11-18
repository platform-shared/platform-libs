using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Platform.Shared.Caching;

namespace Platform.Shared.Tests.Caching;

/// <summary>
/// Redis is read from one key, <c>ConnectionStrings:redis</c>: the former fallback <c>Redis:ConnectionString</c> is not
/// read, and a missing or empty connection string stops the start, naming the key.
/// </summary>
[TestFixture]
public sealed class RedisConnectionStringTests
{
    [TestCase(false)]
    [TestCase(true)]
    public void Redis_OnlyUnderItsFormerKey_ShouldStopTheStart_NamingTheKey(bool cacheOnly)
    {
        var configuration = Configuration("Redis:ConnectionString", "localhost:6379");

        var register = () => cacheOnly
            ? new ServiceCollection().AddPlatformRedisCache(configuration)
            : new ServiceCollection().AddPlatformRedis(configuration);

        register.Should().Throw<InvalidOperationException>().WithMessage("ConnectionStrings:redis*");
    }

    [Test]
    public void Redis_WithAnEmptyConnectionString_ShouldStopTheStart_NamingTheKey()
    {
        var register = () => new ServiceCollection().AddPlatformRedis(Configuration("ConnectionStrings:redis", ""));

        register.Should().Throw<InvalidOperationException>().WithMessage("ConnectionStrings:redis*");
    }

    private static IConfiguration Configuration(string key, string value) =>
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [key] = value }).Build();
}
