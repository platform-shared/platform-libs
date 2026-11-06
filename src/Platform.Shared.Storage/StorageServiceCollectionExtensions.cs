using Amazon.S3;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Platform.Shared.Storage;

/// <summary>
/// Registration helpers for Platform.Shared.Storage services.
/// </summary>
public static class StorageServiceCollectionExtensions
{
    /// <summary>
    /// Registers <see cref="IObjectStorageClient"/> backed by S3-compatible storage (MinIO or AWS S3), with the settings
    /// of <see cref="ObjectStorageOptions"/> (the <c>ObjectStorage</c> section; an invalid or missing one stops the start).
    /// </summary>
    public static IServiceCollection AddPlatformObjectStorage(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddOptions<ObjectStorageOptions>()
            .Bind(configuration.GetSection(ObjectStorageOptions.SectionName))
            .Validate(
                o => Uri.TryCreate(o.ServiceUrl, UriKind.Absolute, out var url) && (url.Scheme == Uri.UriSchemeHttp || url.Scheme == Uri.UriSchemeHttps),
                $"{ObjectStorageOptions.SectionName}:{nameof(ObjectStorageOptions.ServiceUrl)} must be an absolute http(s) address.")
            .Validate(
                o => !string.IsNullOrWhiteSpace(o.AccessKey),
                $"{ObjectStorageOptions.SectionName}:{nameof(ObjectStorageOptions.AccessKey)} is required.")
            .Validate(
                o => !string.IsNullOrWhiteSpace(o.SecretKey),
                $"{ObjectStorageOptions.SectionName}:{nameof(ObjectStorageOptions.SecretKey)} is required.")
            .ValidateOnStart();

        services.AddSingleton<IAmazonS3>(sp =>
        {
            var storage = sp.GetRequiredService<IOptions<ObjectStorageOptions>>().Value;
            var config = new AmazonS3Config
            {
                ServiceURL = storage.ServiceUrl,
                ForcePathStyle = true // Required for MinIO path-style addressing
            };
            return new AmazonS3Client(storage.AccessKey, storage.SecretKey, config);
        });

        services.AddSingleton<IObjectStorageClient, S3ObjectStorageClient>();

        return services;
    }
}
