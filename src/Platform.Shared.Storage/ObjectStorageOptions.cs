namespace Platform.Shared.Storage;

/// <summary>
/// Where the S3-compatible object storage is and how to sign in to it (the <c>ObjectStorage</c> section). An address that
/// is not an absolute http(s) URL, or a missing key, stops the start — instead of failing at the first upload.
/// </summary>
public sealed class ObjectStorageOptions
{
    /// <summary>The configuration section the storage settings are read from.</summary>
    public const string SectionName = "ObjectStorage";

    /// <summary>The storage's address (<c>http://minio:9000</c> for a local MinIO).</summary>
    public string ServiceUrl { get; set; } = string.Empty;

    /// <summary>The access key.</summary>
    public string AccessKey { get; set; } = string.Empty;

    /// <summary>The secret key.</summary>
    public string SecretKey { get; set; } = string.Empty;
}
