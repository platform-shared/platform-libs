namespace Platform.Shared.Storage;

/// <summary>
/// Where the S3-compatible object storage is and how to sign in to it (the <c>ObjectStorage</c> section). An address that
/// is not an absolute http(s) URL, a missing key or region, stops the start — instead of failing at the first upload.
/// </summary>
public sealed class ObjectStorageOptions
{
    /// <summary>The configuration section: <c>ObjectStorage</c>.</summary>
    public const string SectionName = "ObjectStorage";

    /// <summary>The storage's address (<c>http://storage:3900</c> inside a Docker network).</summary>
    public string ServiceUrl { get; set; } = string.Empty;

    /// <summary>The region the requests are signed for: the one the storage is configured with.</summary>
    public string Region { get; set; } = string.Empty;

    /// <summary>The key's id the requests are signed with — the deployment's environment, never committed.</summary>
    public string AccessKey { get; set; } = string.Empty;

    /// <summary>The key's secret — a secret of the deployment's environment.</summary>
    public string SecretKey { get; set; } = string.Empty;
}
