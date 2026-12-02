using FluentAssertions;
using NUnit.Framework;

namespace Platform.Shared.Tests.Kernel.Primitives;

/// <summary>
/// A key the process makes later sorts later — within one millisecond too — in .NET's order of keys and in a database's
/// (the bytes in their written order); it is a UUIDv7 of the current time.
/// </summary>
[TestFixture]
public class GuidV7Tests
{
    [Test]
    public void NewGuid_should_produce_uuids()
    {
        var g1 = GuidV7.NewGuid();
        var g2 = GuidV7.NewGuid();

        g1.Should().NotBe(Guid.Empty);
        g2.Should().NotBe(Guid.Empty);
        g1.Should().NotBe(g2);
    }

    [Test]
    public void UUIDv7_should_be_version_7()
    {
        var guid = GuidV7.NewGuid();
        var version = (guid.ToByteArray()[7] >> 4) & 0xF;
        version.Should().Be(7);
    }

    [Test]
    public void KeysMadeOneAfterAnother_ShouldSortInThatOrder_WithinOneMillisecondToo()
    {
        var keys = Enumerable.Range(0, 20_000).Select(_ => GuidV7.NewGuid()).ToList();

        keys.Should().BeInAscendingOrder().And.OnlyHaveUniqueItems();
        keys.Select(key => key.ToString()).Should().BeInAscendingOrder(StringComparer.Ordinal);
    }

    [Test]
    public void KeysMadeAtOnce_ShouldAllDiffer_EachThreadsInItsOrder()
    {
        var perThread = Enumerable.Range(0, 8).AsParallel().WithDegreeOfParallelism(8)
            .Select(_ => Enumerable.Range(0, 2_000).Select(_ => GuidV7.NewGuid()).ToList())
            .ToList();

        perThread.SelectMany(keys => keys).Should().OnlyHaveUniqueItems();
        perThread.Should().OnlyContain(keys => keys.SequenceEqual(keys.Order()));
    }

    [Test]
    public void AKey_ShouldBeAUuidV7_OfTheCurrentTime()
    {
        var before = TimeProvider.System.GetUtcNow().ToUnixTimeMilliseconds();
        var key = GuidV7.NewGuid();
        var after = TimeProvider.System.GetUtcNow().ToUnixTimeMilliseconds();

        (key.Variant & 0xC).Should().Be(0x8, "the variant of RFC 9562");
        Convert.ToInt64(key.ToString("N")[..12], 16).Should().BeInRange(before, after);
    }
}
