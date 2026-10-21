using FluentAssertions;
using NUnit.Framework;
using Platform.Shared.Caching;

namespace Platform.Shared.Tests.Caching;

/// <summary>Verifies the platform cache-key convention <c>{service}:{entity}:…</c>.</summary>
[TestFixture]
public class CacheKeyTests
{
    [Test]
    public void Of_joins_segments_under_the_platform_root()
    {
        CacheKey.Of("orders", "order", "abc").Should().Be("platform:orders:order:abc");
    }

    [Test]
    public void Of_supports_a_single_segment_group()
    {
        CacheKey.Of("catalog", "featured").Should().Be("platform:catalog:featured");
    }

    [Test]
    public void Of_throws_when_no_segments_given()
    {
        var act = () => CacheKey.Of();

        act.Should().Throw<ArgumentOutOfRangeException>();
    }
}
