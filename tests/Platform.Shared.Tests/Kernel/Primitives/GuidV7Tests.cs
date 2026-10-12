using FluentAssertions;
using NUnit.Framework;
using Platform.Shared.Kernel;

namespace Platform.Shared.Tests.Kernel.Primitives;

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
}
