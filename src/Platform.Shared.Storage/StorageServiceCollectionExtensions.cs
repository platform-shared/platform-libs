using Amazon.S3;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Platform.Shared.Storage;

/// <summary>
/// Registration helpers for Platform.Shared.Storage services.
/// </summary>
public static class StorageServiceCollectionExtensions
{
    /// <summary>
    /// Registers IObjectStorageClient backed by an S3-compatible API (MinIO or AWS S3).
    /// Config is read from the "ObjectStorage" section:
    ///   - ServiceUrl (e.g. http://minio:9000 for local MinIO)
    ///   - AccessKey
    ///   - SecretKey
    /// </summary>
    /// <summary>
    /// Registers IObjectStorageClient backed by S3-compatible storage (MinIO or AWS S3).
    /// Config from "ObjectStorage" section: ServiceUrl, AccessKey, SecretKey.
    /// </summary>
    public static IServiceCollection AddPlatformObjectStorage(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var section = configuration.GetSection("ObjectStorage");

        var config = new AmazonS3Config
        {
            ServiceURL = section.GetValue<string>("ServiceUrl")!,
            ForcePathStyle = true // Required for MinIO path-style addressing
        };

        var accessKey = section.GetValue<string>("AccessKey")!;
        var secretKey = section.GetValue<string>("SecretKey")!;

        services.AddSingleton<IAmazonS3>(_ =>
            new AmazonS3Client(accessKey, secretKey, config));

        services.AddSingleton<IObjectStorageClient, S3ObjectStorageClient>();

        return services;
    }
}
