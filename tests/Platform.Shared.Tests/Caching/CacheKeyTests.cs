using FluentAssertions;
using NUnit.Framework;
using Platform.Shared.Caching;

namespace Platform.Shared.Tests.Caching;

/// <summary>Verifies the platform cache-key convention <c>{service}:{entity}:…</c>.</summary>
[TestFixture]
public class CacheKeyTests
{
    [Test]
    public void Of_joins_segments_with_a_colon()
    {
        CacheKey.Of("orders", "order", "abc").Should().Be("orders:order:abc");
    }

    [Test]
    public void Of_supports_a_two_segment_key()
    {
        CacheKey.Of("catalog", "featured").Should().Be("catalog:featured");
    }

    [Test]
    public void Of_throws_when_no_segments_given()
    {
        var act = () => CacheKey.Of();

        act.Should().Throw<ArgumentOutOfRangeException>();
    }
}
