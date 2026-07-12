using Amazon.S3;

namespace Platform.Shared.Storage;

/// <summary>
/// S3-compatible object storage client implementation.
/// Works with MinIO by setting the ServiceURL in config.
/// </summary>
public sealed class S3ObjectStorageClient : IObjectStorageClient
{
    private readonly IAmazonS3 _s3;

    public S3ObjectStorageClient(IAmazonS3 s3)
    {
        _s3 = s3;
    }

    public async Task PutObjectAsync(string bucket, string key, Stream content, string contentType, CancellationToken ct = default)
    {
        var request = new Amazon.S3.Model.PutObjectRequest
        {
            BucketName = bucket,
            Key = key,
            InputStream = content,
            ContentType = contentType
        };

        await _s3.PutObjectAsync(request, ct);
    }

    public async Task<Stream> GetObjectAsync(string bucket, string key, CancellationToken ct = default)
    {
        var response = await _s3.GetObjectAsync(bucket, key, ct);
        return response.ResponseStream;
    }

    public async Task DeleteObjectAsync(string bucket, string key, CancellationToken ct = default)
    {
        await _s3.DeleteObjectAsync(bucket, key, ct);
    }

    public async Task<bool> ObjectExistsAsync(string bucket, string key, CancellationToken ct = default)
    {
        try
        {
            await _s3.GetObjectMetadataAsync(bucket, key, ct);
            return true;
        }
        catch (Amazon.S3.Model.AmazonS3Exception ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return false;
        }
    }
}