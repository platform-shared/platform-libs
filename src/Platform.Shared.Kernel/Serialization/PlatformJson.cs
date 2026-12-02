using System.Text.Json;
using System.Text.Json.Serialization;

namespace Platform.Shared.Kernel.Serialization;

/// <summary>
/// The platform's JSON policy, the same on every channel — HTTP, the bus, SignalR, the cache, a service's own components
/// — so a payload written on one reads back alike on another; an application changes it in one place,
/// <c>AddPlatformJson(configure)</c>.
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
        // A number travels as a number only: ASP.NET's own options also read one from a string ("5"), which the bus and
        // the cache refuse, and the API document then types every number "integer or string".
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
