using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Platform.Shared.Kernel.Serialization;

namespace Platform.Shared.Web;

/// <summary>The platform's JSON policy in a service — the one place an application changes it.</summary>
public static class JsonExtensions
{
    /// <summary>
    /// The platform's JSON policy, changed by <paramref name="configure"/> when given: one
    /// <see cref="JsonSerializerOptions"/> registered for any component to inject (the cache, a service's own), the HTTP
    /// endpoints' JSON, and the <see cref="PlatformJsonPolicy"/> the bus (<c>AddPlatformMassTransit</c>) and SignalR
    /// (<see cref="AddPlatformJsonProtocol"/>) apply. Called once, before those.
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
