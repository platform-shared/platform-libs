namespace Platform.Shared.Storage;

/// <summary>
/// Abstraction over S3-compatible object storage (MinIO/AWS S3).
/// All service code uses this interface — never reference S3 SDK directly.
/// </summary>
public interface IObjectStorageClient
{
    /// <summary>
    /// Upload an object to the specified bucket.
    /// </summary>
    /// <summary>
    /// Upload an object to the specified bucket.
    /// </summary>
    Task PutObjectAsync(string bucket, string key, Stream content, string contentType, CancellationToken ct = default);

    /// <summary>
    /// Download an object from the specified bucket.
    /// </summary>
    /// <summary>
    /// Download an object from the specified bucket.
    /// </summary>
    Task<Stream> GetObjectAsync(string bucket, string key, CancellationToken ct = default);

    /// <summary>
    /// Delete an object from the specified bucket.
    /// </summary>
    /// <summary>
    /// Delete an object from the specified bucket.
    /// </summary>
    Task DeleteObjectAsync(string bucket, string key, CancellationToken ct = default);

    /// <summary>
    /// Check whether an object exists in the specified bucket.
    /// </summary>
    /// <summary>
    /// Check whether an object exists in the specified bucket.
    /// </summary>
    Task<bool> ObjectExistsAsync(string bucket, string key, CancellationToken ct = default);
}
