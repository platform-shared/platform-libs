using System.Net;
using FluentAssertions;
using NUnit.Framework;
using Platform.Shared.Web;

namespace Platform.Shared.Tests.Web;

/// <summary>
/// The network a client is counted as: an IPv4 address alone; an IPv6 address by its /64 — the prefix one home or device is
/// given, inside which a client takes any address it likes; an IPv4 address carried in IPv6 as the IPv4 one.
/// </summary>
[TestFixture]
public class ClientNetworksTests
{
    [TestCase("203.0.113.7", "203.0.113.7")]
    [TestCase("2001:db8:1:2:aaaa:bbbb:cccc:dddd", "2001:db8:1:2::/64")]
    [TestCase("2001:db8:1:2::1", "2001:db8:1:2::/64")]
    [TestCase("::ffff:203.0.113.7", "203.0.113.7")]
    [TestCase("::1", "::/64")]
    public void AnAddress_ShouldBeCountedAsItsNetwork(string address, string network) =>
        ClientNetworks.Of(IPAddress.Parse(address)).Should().Be(network);

    [Test]
    public void NoAddress_ShouldBeNoNetwork() =>
        ClientNetworks.Of(null).Should().BeNull();
}
