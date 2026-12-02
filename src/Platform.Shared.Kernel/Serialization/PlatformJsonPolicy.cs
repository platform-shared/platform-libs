using System.Text.Json;

namespace Platform.Shared.Kernel.Serialization;

/// <summary>
/// The composed JSON policy — the platform defaults plus an application's central override — captured
/// once at registration so every serialization sink applies the SAME policy to its own options object.
/// Registered as a singleton by <c>AddPlatformJson</c> and resolved by the bus / SignalR wiring; the
/// cache and a service's own components instead inject the single built <see cref="JsonSerializerOptions"/>.
/// </summary>
public sealed class PlatformJsonPolicy(Action<JsonSerializerOptions> apply)
{
    /// <summary>The platform default policy, with no application override (a safe fallback).</summary>
    public static PlatformJsonPolicy Default { get; } = new(PlatformJson.ApplyDefaults);

    /// <summary>Applies the policy to a framework's own options (a bus's, SignalR's), in place.</summary>
    public void Apply(JsonSerializerOptions options) => apply(options);
}
