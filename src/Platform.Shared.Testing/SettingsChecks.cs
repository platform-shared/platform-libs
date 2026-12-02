using Microsoft.Extensions.Configuration;

namespace Platform.Shared.Testing;

/// <summary>Checks of a service's committed settings; no host needed.</summary>
public static class SettingsChecks
{
    /// <summary>
    /// The keys of a settings file (a service's <c>appsettings.json</c>) the product's behaviour does not cover, in order —
    /// the environment's (an address, a connection string, a secret), which belong to the deployment's environment file. A
    /// key is covered when <paramref name="behaviour"/> names it or a section above it (<c>Messaging</c> covers
    /// <c>Messaging:Retry:Intervals:0</c>).
    /// </summary>
    public static IReadOnlyList<string> EnvironmentKeysIn(string settingsFile, params string[] behaviour)
    {
        var settings = new ConfigurationBuilder().AddJsonFile(Path.GetFullPath(settingsFile), optional: false).Build();
        return settings.AsEnumerable()
            .Where(setting => setting.Value is not null)
            .Select(setting => setting.Key)
            .Where(key => !behaviour.Any(covered =>
                key.Equals(covered, StringComparison.OrdinalIgnoreCase)
                || key.StartsWith(covered + ConfigurationPath.KeyDelimiter, StringComparison.OrdinalIgnoreCase)))
            .Order(StringComparer.Ordinal)
            .ToList();
    }
}
