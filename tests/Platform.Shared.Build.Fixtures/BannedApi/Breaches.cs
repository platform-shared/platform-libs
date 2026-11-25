using Microsoft.Extensions.Configuration;

namespace BannedApi;

/// <summary>The banned APIs: a random key, the clock read directly, a setting read by its key.</summary>
public static class Breaches
{
    public static Guid Key() => Guid.NewGuid();

    public static DateTime Now() => DateTime.UtcNow;

    public static string? Setting(IConfiguration configuration) => configuration.GetValue<string>("Some:Key");
}
