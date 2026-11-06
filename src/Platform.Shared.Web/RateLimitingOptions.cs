namespace Platform.Shared.Web;

/// <summary>
/// The limits of the API's rate limiter (<see cref="RateLimitingExtensions.AddPlatformRateLimiting"/>), from the
/// <c>RateLimiting</c> section: writes and reads each have a fixed window of their own. A limit or a window that is not
/// positive stops the start.
/// </summary>
public sealed class RateLimitingOptions
{
    /// <summary>The configuration section the limits are read from.</summary>
    public const string SectionName = "RateLimiting";

    /// <summary>Writes (POST, PUT, PATCH, DELETE) one user — or one client address when anonymous — may make per window.</summary>
    public int PermitLimit { get; set; } = 30;

    /// <summary>The length of the writes' window, in seconds.</summary>
    public int WindowSeconds { get; set; } = 60;

    /// <summary>Reads (GET, HEAD) one user — or one client address when anonymous — may make per window.</summary>
    public int ReadPermitLimit { get; set; } = 300;

    /// <summary>The length of the reads' window, in seconds.</summary>
    public int ReadWindowSeconds { get; set; } = 60;
}
