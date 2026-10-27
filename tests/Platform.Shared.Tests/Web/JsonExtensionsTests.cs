using System.Text.Json;
using System.Text.Json.Serialization;
using FluentAssertions;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NUnit.Framework;
using Platform.Shared.Kernel.Serialization;
using Platform.Shared.Web;

namespace Platform.Shared.Tests.Web;

/// <summary>
/// Verifies <see cref="JsonExtensions.AddPlatformJson"/> registers one shared, policy-shaped
/// <see cref="JsonSerializerOptions"/> and the <see cref="PlatformJsonPolicy"/>, and that the central
/// override is layered on top of the canonical defaults (not instead of them).
/// </summary>
[TestFixture]
public class JsonExtensionsTests
{
    [Test]
    public void AddPlatformJson_registers_a_shared_options_instance_with_the_defaults()
    {
        using var provider = new ServiceCollection().AddPlatformJson().BuildServiceProvider();

        var options = provider.GetRequiredService<JsonSerializerOptions>();

        options.PropertyNamingPolicy.Should().Be(JsonNamingPolicy.CamelCase);
        options.PropertyNameCaseInsensitive.Should().BeTrue();
        options.DefaultIgnoreCondition.Should().Be(JsonIgnoreCondition.WhenWritingNull);
        options.Converters.OfType<JsonStringEnumConverter>().Should().ContainSingle();
    }

    [Test]
    public void AddPlatformJson_registers_the_policy_for_the_bus_and_signalr_to_resolve()
    {
        using var provider = new ServiceCollection().AddPlatformJson().BuildServiceProvider();

        provider.GetService<PlatformJsonPolicy>().Should().NotBeNull();
    }

    [Test]
    public void AddPlatformJson_layers_the_central_override_on_top_of_the_defaults()
    {
        using var provider = new ServiceCollection()
            .AddPlatformJson(o => o.WriteIndented = true)
            .BuildServiceProvider();

        var options = provider.GetRequiredService<JsonSerializerOptions>();

        // The override took effect...
        options.WriteIndented.Should().BeTrue();
        // ...without discarding the canonical defaults.
        options.PropertyNamingPolicy.Should().Be(JsonNamingPolicy.CamelCase);
    }

    [Test]
    public void AddPlatformJson_applies_the_same_override_through_the_resolved_policy()
    {
        using var provider = new ServiceCollection()
            .AddPlatformJson(o => o.WriteIndented = true)
            .BuildServiceProvider();

        var fresh = new JsonSerializerOptions();
        provider.GetRequiredService<PlatformJsonPolicy>().Apply(fresh);

        fresh.WriteIndented.Should().BeTrue();
        fresh.PropertyNamingPolicy.Should().Be(JsonNamingPolicy.CamelCase);
    }

    [Test]
    public void AddPlatformJsonProtocol_applies_the_policy_and_the_override_to_signalr_payloads()
    {
        var services = new ServiceCollection().AddPlatformJson(o => o.WriteIndented = true);
        services.AddSignalR().AddPlatformJsonProtocol();
        using var provider = services.BuildServiceProvider();

        var payload = provider.GetRequiredService<IOptions<JsonHubProtocolOptions>>().Value.PayloadSerializerOptions;

        payload.PropertyNamingPolicy.Should().Be(JsonNamingPolicy.CamelCase);
        payload.DefaultIgnoreCondition.Should().Be(JsonIgnoreCondition.WhenWritingNull);
        payload.Converters.OfType<JsonStringEnumConverter>().Should().ContainSingle();
        payload.WriteIndented.Should().BeTrue("the central override reaches SignalR too");
    }
}
