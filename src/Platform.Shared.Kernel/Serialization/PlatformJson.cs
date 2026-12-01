using System.Text.Json;
using System.Text.Json.Serialization;

namespace Platform.Shared.Kernel.Serialization;

/// <summary>
/// The platform's single, canonical JSON policy. Every place that (de)serializes JSON — HTTP
/// (Minimal API), the message bus (MassTransit), SignalR, the Redis cache and a service's own components —
/// applies THIS policy, so a payload written on one channel always reads back identically on another.
/// These settings are the DEFAULT; an application overrides them centrally, in one place, via
/// <c>AddPlatformJson(configure)</c>. No component bakes its own ad-hoc options.
/// </summary>
public static class PlatformJson
{
    /// <summary>
    /// Stamps the canonical defaults onto an existing options instance. Frameworks (ASP.NET, MassTransit,
    /// SignalR) own their own <see cref="JsonSerializerOptions"/>, so the policy is applied in place
    /// rather than replacing the instance (preserving any converters the framework added itself).
    /// </summary>
    public static void ApplyDefaults(JsonSerializerOptions options)
    {
        options.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
        options.PropertyNameCaseInsensitive = true;
        // Nulls are written explicitly: a nullable property is always present (as `null`), so payloads
        // match the schemas generated from the C# contracts (`T | null`, required). Set explicitly
        // because the policy is stamped onto framework-owned options whose own default may differ.
        options.DefaultIgnoreCondition = JsonIgnoreCondition.Never;
        // A number travels as a number only. ASP.NET's own options read one from a string too ("5"), which the bus
        // and the cache would refuse, and which made the API document type every number "integer or string".
        options.NumberHandling = JsonNumberHandling.Strict;
        // An enum travels by name only, as the responses and the OpenAPI document spell it: with numbers
        // allowed, 1 would read as a member under a spelling no contract names, and 9 as a value of none.
        if (!options.Converters.Any(c => c is JsonStringEnumConverter))
        {
            options.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false));
        }
    }

    /// <summary>A fresh options instance with the canonical defaults applied.</summary>
    public static JsonSerializerOptions CreateDefault()
    {
        var options = new JsonSerializerOptions();
        ApplyDefaults(options);
        return options;
    }
}
