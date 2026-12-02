using System.Net;
using Amazon.S3;
using Amazon.S3.Model;

namespace Platform.Shared.Storage;

/// <summary>
/// <see cref="IObjectStorageClient"/> over the AWS S3 SDK, for any S3-compatible storage (the client is configured by
/// <see cref="StorageServiceCollectionExtensions.AddPlatformObjectStorage"/>).
/// </summary>
public sealed class S3ObjectStorageClient(IAmazonS3 s3) : IObjectStorageClient
{
    /// <inheritdoc/>
    public async Task EnsureBucketAsync(string bucket, CancellationToken ct = default)
    {
        try
        {
            await s3.GetBucketLocationAsync(bucket, ct);
        }
        catch (AmazonS3Exception e) when (e.StatusCode == HttpStatusCode.NotFound)
        {
            try
            {
                await s3.PutBucketAsync(bucket, ct);
            }
            catch (AmazonS3Exception created) when (created.ErrorCode == "BucketAlreadyOwnedByYou")
            {
                // Another instance of the service created it in between.
            }
        }
    }

    /// <inheritdoc/>
    public async Task PutObjectAsync(string bucket, string key, Stream content, string contentType, CancellationToken ct = default)
    {
        var request = new PutObjectRequest
        {
            BucketName = bucket,
            Key = key,
            InputStream = content,
            ContentType = contentType,
        };
        await s3.PutObjectAsync(request, ct);
    }

    /// <inheritdoc/>
    public async Task<StoredObject?> GetObjectAsync(string bucket, string key, CancellationToken ct = default)
    {
        try
        {
            var response = await s3.GetObjectAsync(bucket, key, ct);
            return new StoredObject(
                response.ResponseStream, response.Headers.ContentType, response.ETag, response.ContentLength, response);
        }
        catch (AmazonS3Exception e) when (e.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    /// <inheritdoc/>
    public async Task DeleteObjectAsync(string bucket, string key, CancellationToken ct = default) =>
        await s3.DeleteObjectAsync(bucket, key, ct);

    /// <inheritdoc/>
    public async Task<int> DeletePrefixAsync(string bucket, string prefix, CancellationToken ct = default)
    {
        var removed = 0;
        var request = new ListObjectsV2Request { BucketName = bucket, Prefix = prefix };
        ListObjectsV2Response page;
        do
        {
            page = await s3.ListObjectsV2Async(request, ct);
            var keys = (page.S3Objects ?? []).Select(o => new KeyVersion { Key = o.Key }).ToList();
            if (keys.Count > 0)
            {
                var deleted = await s3.DeleteObjectsAsync(new DeleteObjectsRequest { BucketName = bucket, Objects = keys }, ct);
                removed += deleted.DeletedObjects.Count;
            }

            request.ContinuationToken = page.NextContinuationToken;
        }
        while (page.IsTruncated == true);

        return removed;
    }

    /// <inheritdoc/>
    public async Task<bool> ObjectExistsAsync(string bucket, string key, CancellationToken ct = default)
    {
        try
        {
            await s3.GetObjectMetadataAsync(bucket, key, ct);
            return true;
        }
        catch (AmazonS3Exception e) when (e.StatusCode == HttpStatusCode.NotFound)
        {
            return false;
        }
    }
}
