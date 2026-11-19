using Amazon.Runtime;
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
    /// Registers <see cref="IObjectStorageClient"/> backed by S3-compatible storage, with the settings of
    /// <see cref="ObjectStorageOptions"/> (the <c>ObjectStorage</c> section; an invalid or missing one stops the start),
    /// and creates <paramref name="buckets"/> — the service's own — at start, before it takes requests.
    /// </summary>
    public static IServiceCollection AddPlatformObjectStorage(
        this IServiceCollection services,
        IConfiguration configuration,
        params string[] buckets)
    {
        services.AddOptions<ObjectStorageOptions>()
            .Bind(configuration.GetSection(ObjectStorageOptions.SectionName))
            .Validate(
                o => Uri.TryCreate(o.ServiceUrl, UriKind.Absolute, out var url) && (url.Scheme == Uri.UriSchemeHttp || url.Scheme == Uri.UriSchemeHttps),
                $"{ObjectStorageOptions.SectionName}:{nameof(ObjectStorageOptions.ServiceUrl)} must be an absolute http(s) address.")
            .Validate(
                o => !string.IsNullOrWhiteSpace(o.Region),
                $"{ObjectStorageOptions.SectionName}:{nameof(ObjectStorageOptions.Region)} is required.")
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
                AuthenticationRegion = storage.Region,
                // A bucket in the path, not in the host name: the storage is one host inside the network.
                ForcePathStyle = true,
                // The SDK's default adds checksums to every request in a trailer of a chunked body, which S3-compatible
                // storages need not understand (Garage refuses the request: "Invalid payload signature"); only where an
                // operation requires one.
                RequestChecksumCalculation = RequestChecksumCalculation.WHEN_REQUIRED,
                ResponseChecksumValidation = ResponseChecksumValidation.WHEN_REQUIRED,
            };
            return new AmazonS3Client(storage.AccessKey, storage.SecretKey, config);
        });

        services.AddSingleton<IObjectStorageClient, S3ObjectStorageClient>();
        services.AddHostedService(sp => new ObjectStorageBuckets(sp.GetRequiredService<IObjectStorageClient>(), buckets));

        return services;
    }
}
