using Microsoft.Extensions.Hosting;

namespace Platform.Shared.Storage;

/// <summary>
/// Creates the service's buckets at start, before it takes requests — a service owns its buckets as it owns its schema.
/// A storage that cannot be reached stops the start.
/// </summary>
internal sealed class ObjectStorageBuckets(IObjectStorageClient storage, IReadOnlyList<string> buckets) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        foreach (var bucket in buckets)
        {
            await storage.EnsureBucketAsync(bucket, cancellationToken);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
