using FluentAssertions;
using MassTransit;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NUnit.Framework;
using Platform.Shared.Messaging;
using Platform.Shared.Security;
using Platform.Shared.Storage;
using Platform.Shared.Testing;
using Platform.Shared.Web;

namespace Platform.Shared.Tests.Configuration;

/// <summary>
/// Every settings section a platform registration reads is checked when the service starts: a missing or invalid value
/// stops the start with an error naming its key, instead of a silent fallback or a failure at the first request; valid
/// settings start.
/// </summary>
[TestFixture]
public sealed class SettingsValidationTests
{
    private delegate void Register(IServiceCollection services, IConfiguration configuration);

    private static readonly Dictionary<string, string?> Storage = new()
    {
        ["ObjectStorage:ServiceUrl"] = "http://localhost:3900",
        ["ObjectStorage:Region"] = "garage",
        ["ObjectStorage:AccessKey"] = "test-access-key",
        ["ObjectStorage:SecretKey"] = "test-secret-key"
    };

    private static readonly Dictionary<string, string?> Auth = new()
    {
        ["Auth:Authority"] = "http://localhost:5100",
        ["Auth:Audience"] = "platform"
    };

    [TestCase("RateLimiting:PermitLimit", "0")]
    [TestCase("RateLimiting:WindowSeconds", "-1")]
    [TestCase("RateLimiting:ReadPermitLimit", "0")]
    [TestCase("RateLimiting:ReadWindowSeconds", "0")]
    public async Task ARateLimitNotPositive_ShouldStopTheStart(string key, string value)
        => (await StartFailure(new() { [key] = value }, (services, configuration) => services.AddPlatformRateLimiting(configuration)))
            .Should().Contain(key);

    [TestCase("ForwardedHeaders:KnownProxies:0", "not-an-address", "ForwardedHeaders:KnownProxies")]
    [TestCase("ForwardedHeaders:KnownNetworks:0", "not-a-network", "ForwardedHeaders:KnownNetworks")]
    public async Task ATrustedProxyThatIsNotAnAddress_ShouldStopTheStart(string key, string value, string named)
        => (await StartFailure(new() { [key] = value }, (services, _) => services.AddPlatformWeb()))
            .Should().Contain(named);

    [TestCase("ObjectStorage:ServiceUrl", null)]
    [TestCase("ObjectStorage:ServiceUrl", "/relative")]
    [TestCase("ObjectStorage:Region", null)]
    [TestCase("ObjectStorage:AccessKey", null)]
    [TestCase("ObjectStorage:SecretKey", "")]
    public async Task AnObjectStorageSettingMissingOrInvalid_ShouldStopTheStart(string key, string? value)
        => (await StartFailure(With(Storage, key, value), (services, configuration) => services.AddPlatformObjectStorage(configuration)))
            .Should().Contain(key);

    [TestCase("Auth:Authority", null, "Auth:Authority")]
    [TestCase("Auth:Authority", "/relative", "Auth:Authority")]
    [TestCase("Auth:Authority", "http://identity.example.com", "Auth:Authority must be an https address")]
    [TestCase("Auth:Audience", null, "Auth:Audience")]
    public async Task ATokenValidationSettingMissingOrInvalid_ShouldStopTheStart(string key, string? value, string named)
        => (await StartFailure(With(Auth, key, value), (services, configuration) => services.AddPlatformSecurity(configuration)))
            .Should().Contain(named);

    [TestCase("https://auth.example.com", true)]
    [TestCase("http://localhost:5100", false)]
    [TestCase("http://auth.localhost", false)]
    public async Task TheAuthoritysScheme_ShouldDecideWhetherItsMetadataNeedsHttps(string authority, bool requireHttps)
    {
        using var host = Build(With(Auth, "Auth:Authority", authority), (services, configuration) => services.AddPlatformSecurity(configuration));
        await host.StartAsync();

        host.Services.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>().Get(JwtBearerDefaults.AuthenticationScheme)
            .RequireHttpsMetadata.Should().Be(requireHttps);
        await host.StopAsync();
    }

    [Test]
    public async Task ABrokerWithoutAHost_ShouldStopTheStart()
        => (await StartFailure([], (services, configuration) => services.AddPlatformMassTransitConsumers<BusContext>(configuration, _ => { })))
            .Should().Contain("RabbitMQ:Host");

    [Test]
    public void TheBus_ShouldUseTheConfiguredBroker_NeverALocalOne()
    {
        using var host = Build(
            new() { ["RabbitMQ:Host"] = TestBroker.UnreachableHost },
            (services, configuration) => services.AddPlatformMassTransitConsumers<BusContext>(configuration, _ => { }));

        // Resolving the bus builds it without starting it: its address names the broker it would connect to.
        host.Services.GetRequiredService<IBus>().Address.Host.Should().Be(TestBroker.UnreachableHost);
    }

    /// <summary>The database a consumer's inbox would live in; these checks never reach it.</summary>
    private sealed class BusContext(DbContextOptions<BusContext> options) : DbContext(options);

    [Test]
    public async Task ValidSettings_ShouldStart()
    {
        TestLog.Arrange("every section valid — the rate limits by their defaults, no trusted proxy");
        var settings = new Dictionary<string, string?>(Storage.Concat(Auth))
        {
            ["ForwardedHeaders:KnownProxies:0"] = "10.0.0.5",
            ["ForwardedHeaders:KnownNetworks:0"] = "10.0.0.0/24"
        };
        using var host = Build(settings, (services, configuration) =>
        {
            services.AddPlatformWeb();
            services.AddPlatformRateLimiting(configuration);
            services.AddPlatformObjectStorage(configuration);
            services.AddPlatformSecurity(configuration);
        });

        TestLog.Act("start the host");
        var start = async () => await host.StartAsync();

        TestLog.Assert("it starts, and the limits are the defaults");
        await start.Should().NotThrowAsync();
        host.Services.GetRequiredService<IOptions<RateLimitingOptions>>().Value.ReadPermitLimit.Should().Be(300);
        await host.StopAsync();
    }

    private static Dictionary<string, string?> With(Dictionary<string, string?> valid, string key, string? value)
        => new(valid) { [key] = value };

    private static async Task<string> StartFailure(Dictionary<string, string?> settings, Register register)
    {
        using var host = Build(settings, register);
        var start = async () => await host.StartAsync();
        return (await start.Should().ThrowAsync<OptionsValidationException>()).Which.Message;
    }

    private static IHost Build(Dictionary<string, string?> settings, Register register)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.AddInMemoryCollection(settings);
        builder.Logging.AddPlatformTestLogging();
        register(builder.Services, builder.Configuration);
        return builder.Build();
    }
}
