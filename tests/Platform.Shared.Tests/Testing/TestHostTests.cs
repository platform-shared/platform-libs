using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NUnit.Framework;
using Platform.Shared.Testing;

namespace Platform.Shared.Tests.Testing;

[TestFixture]
public sealed class TestHostTests
{
    [Test]
    public void TheTestHost_ShouldRunOnTheGivenStores_AndNeverOnTheLocalBroker()
    {
        using var host = Build(web => web.UsePlatformTestHost("Host=db", "redis:1"));
        var configuration = host.Services.GetRequiredService<IConfiguration>();

        configuration["ConnectionStrings:Default"].Should().Be("Host=db");
        configuration["ConnectionStrings:redis"].Should().Be("redis:1");
        configuration["RabbitMQ:Host"].Should().Be(TestBroker.UnreachableHost);
        configuration["Auth:Authority"].Should().Be(TestHostExtensions.IdentityProviderAddress);
        configuration["Diagnostics:ApiDocument"].Should().Be("true", "a test reads the API document");
        host.Services.GetRequiredService<IHostEnvironment>().EnvironmentName.Should().Be("Testing");
    }

    [Test]
    public void TheTestHost_WithoutRedis_ShouldNameNone()
    {
        using var host = Build(web => web.UsePlatformTestHost("Host=db"));

        host.Services.GetRequiredService<IConfiguration>()["ConnectionStrings:redis"].Should().BeNull();
    }

    [Test]
    public void AFixturesOwnSetting_ShouldOverrideTheTestHost()
    {
        using var host = Build(web => web.UsePlatformTestHost("Host=db").UseSetting("RabbitMQ:Host", "broker.test"));

        host.Services.GetRequiredService<IConfiguration>()["RabbitMQ:Host"].Should().Be("broker.test");
    }

    private static IHost Build(Action<IWebHostBuilder> configure) =>
        new HostBuilder()
            .ConfigureWebHost(web =>
            {
                web.UseTestServer();
                web.Configure(_ => { });
                configure(web);
            })
            .Build();
}
