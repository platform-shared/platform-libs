using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Platform.Shared.Kernel.Serialization;

namespace Platform.Shared.Web;

/// <summary>
/// Wires the platform's single JSON policy into a service. One canonical policy is the source of
/// truth for every channel; this is where an application configures it, centrally, in one place.
/// </summary>
public static class JsonExtensions
{
    /// <summary>
    /// Registers the platform JSON policy. Builds one <see cref="JsonSerializerOptions"/> from the
    /// canonical defaults plus the optional central <paramref name="configure"/> override, registers
    /// it as a singleton (inject it anywhere — the Redis cache, a service's own components, ...), and applies
    /// the same policy to ASP.NET Minimal API JSON. The message bus (<c>AddPlatformMassTransit</c>) and
    /// SignalR (<c>AddPlatformJsonProtocol</c>) pick up the SAME policy via the registered
    /// <see cref="PlatformJsonPolicy"/>. Call once at startup, before those.
    /// </summary>
    public static IServiceCollection AddPlatformJson(
        this IServiceCollection services,
        Action<JsonSerializerOptions>? configure = null)
    {
        var policy = new PlatformJsonPolicy(options =>
        {
            PlatformJson.ApplyDefaults(options);
            configure?.Invoke(options);
        });
        services.AddSingleton(policy);

        var shared = new JsonSerializerOptions();
        policy.Apply(shared);
        services.AddSingleton(shared);

        services.ConfigureHttpJsonOptions(http => policy.Apply(http.SerializerOptions));
        return services;
    }

    /// <summary>
    /// Applies the platform JSON policy to SignalR's JSON hub protocol, so real-time pushes carry the
    /// same payload shape as HTTP responses and bus messages. Requires <see cref="AddPlatformJson"/>.
    /// </summary>
    public static ISignalRServerBuilder AddPlatformJsonProtocol(this ISignalRServerBuilder signalr)
    {
        signalr.Services.AddSingleton<IConfigureOptions<JsonHubProtocolOptions>, PlatformHubJsonConfigurator>();
        return signalr;
    }

    private sealed class PlatformHubJsonConfigurator(PlatformJsonPolicy policy)
        : IConfigureOptions<JsonHubProtocolOptions>
    {
        public void Configure(JsonHubProtocolOptions options) => policy.Apply(options.PayloadSerializerOptions);
    }
}
