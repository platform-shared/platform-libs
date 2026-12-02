namespace Platform.Shared.Storage;

/// <summary>
/// S3-compatible object storage. Service code uses this interface, never the S3 SDK directly.
/// </summary>
public interface IObjectStorageClient
{
    /// <summary>Creates the bucket unless it exists (owned by these credentials already counts as existing).</summary>
    Task EnsureBucketAsync(string bucket, CancellationToken ct = default);

    /// <summary>Writes an object, replacing one under the same key.</summary>
    Task PutObjectAsync(string bucket, string key, Stream content, string contentType, CancellationToken ct = default);

    /// <summary>
    /// Opens an object for reading, with its content type and ETag; null when there is no such object. The caller
    /// disposes the result, which closes the connection to the storage.
    /// </summary>
    Task<StoredObject?> GetObjectAsync(string bucket, string key, CancellationToken ct = default);

    /// <summary>Removes an object; removing a missing one is not an error.</summary>
    Task DeleteObjectAsync(string bucket, string key, CancellationToken ct = default);

    /// <summary>Removes every object whose key starts with <paramref name="prefix"/>; returns how many were removed.</summary>
    Task<int> DeletePrefixAsync(string bucket, string prefix, CancellationToken ct = default);

    /// <summary>Whether an object is stored under <paramref name="key"/> — read from its metadata, without its content.</summary>
    Task<bool> ObjectExistsAsync(string bucket, string key, CancellationToken ct = default);
}
