namespace Platform.Shared.Bff;

/// <summary>
/// The release a BFF reports, the <c>Platform</c> section: the version of the platform the deployment runs (the bundle of
/// its components), not this BFF's own build version, which <c>/version</c> serves. The deployment gives it; required.
/// </summary>
public sealed class PlatformReleaseOptions
{
    /// <summary>The configuration section: <c>Platform</c>.</summary>
    public const string SectionName = "Platform";

    /// <summary>The platform release version (for example <c>0.4.2</c>), or what a development stack calls itself.</summary>
    public string Version { get; init; } = string.Empty;
}
