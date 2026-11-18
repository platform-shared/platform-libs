using FluentAssertions;
using NUnit.Framework;
using Platform.Shared.Kernel.Hosting;

namespace Platform.Shared.Tests.Kernel.Hosting;

/// <summary>A public address is https, or plain http only when it is local to the machine.</summary>
[TestFixture]
public sealed class PublicAddressTests
{
    [TestCase("http://localhost:5100")]
    [TestCase("http://LOCALHOST")]
    [TestCase("http://auth.localhost")]
    [TestCase("http://auth.platform.localhost:8080/path")]
    [TestCase("http://127.0.0.1:5200")]
    [TestCase("http://[::1]:5300")]
    public void ALocalAddress_ShouldBeLocal_AndAllowedOverHttp(string address)
    {
        PublicAddress.IsLocal(new Uri(address)).Should().BeTrue();
        PublicAddress.IsAllowed(new Uri(address)).Should().BeTrue();
    }

    [TestCase("http://auth.example.com")]
    [TestCase("http://localhost.example.com")]
    [TestCase("http://mylocalhost")]
    [TestCase("http://10.0.0.5")]
    public void AnAddressElsewhere_ShouldNotBeLocal_NorAllowedOverHttp(string address)
    {
        PublicAddress.IsLocal(new Uri(address)).Should().BeFalse();
        PublicAddress.IsAllowed(new Uri(address)).Should().BeFalse();
    }

    [TestCase("https://auth.example.com")]
    [TestCase("https://localhost:5101")]
    public void AnHttpsAddress_ShouldBeAllowed(string address)
        => PublicAddress.IsAllowed(new Uri(address)).Should().BeTrue();

    [TestCase("ftp://localhost")]
    [TestCase("/signin-oidc")]
    public void AnotherSchemeOrARelativeAddress_ShouldNotBeAllowed(string address)
        => PublicAddress.IsAllowed(new Uri(address, UriKind.RelativeOrAbsolute)).Should().BeFalse();
}
