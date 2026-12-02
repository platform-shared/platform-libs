using System.Text;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Microsoft.AspNetCore.Hosting;

namespace Platform.Shared.Testing;

/// <summary>
/// The S3-compatible object storage a test runs on: Garage (<see cref="TestImages.Garage"/>), one node set up at start,
/// with one access key that may create buckets — the way the local stack and production run it.
/// </summary>
public sealed class TestObjectStorage(IContainer container) : IAsyncDisposable
{
    /// <summary>The region the storage is configured with (requests are signed for it).</summary>
    public const string Region = "garage";

    /// <summary>The test key: Garage wants an id of "GK" and 32 hex digits, a secret of 64 hex digits.</summary>
    public const string AccessKey = "GK00000000000000000000000000000001";

    /// <summary>The test key's secret.</summary>
    public const string SecretKey = "0000000000000000000000000000000000000000000000000000000000000001";

    private const int S3Port = 3900;

    private const string Configuration = """
        metadata_dir = "/var/lib/garage/meta"
        data_dir = "/var/lib/garage/data"
        db_engine = "sqlite"
        replication_factor = 1
        rpc_bind_addr = "[::]:3901"
        rpc_public_addr = "127.0.0.1:3901"
        rpc_secret = "0000000000000000000000000000000000000000000000000000000000000001"

        [s3_api]
        s3_region = "garage"
        api_bind_addr = "[::]:3900"
        """;

    /// <summary>The storage's address from the test's process.</summary>
    public string ServiceUrl => $"http://{container.Hostname}:{container.GetMappedPublicPort(S3Port)}";

    /// <summary>Starts it; it answers once its S3 API listens.</summary>
    public static async Task<TestObjectStorage> StartAsync()
    {
        var container = new ContainerBuilder(TestImages.Garage)
            .WithResourceMapping(Encoding.UTF8.GetBytes(Configuration), "/etc/garage.toml")
            .WithEnvironment("GARAGE_DEFAULT_ACCESS_KEY", AccessKey)
            .WithEnvironment("GARAGE_DEFAULT_SECRET_KEY", SecretKey)
            .WithCommand("/garage", "server", "--single-node", "--default-access-key")
            .WithPortBinding(S3Port, assignRandomHostPort: true)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged("S3 API server listening"))
            .Build();
        await container.StartAsync();
        return new TestObjectStorage(container);
    }

    /// <summary>The <c>ObjectStorage</c> settings of a test host, pointed at this storage.</summary>
    public IWebHostBuilder ApplyTo(IWebHostBuilder builder) => builder
        .UseSetting("ObjectStorage:ServiceUrl", ServiceUrl)
        .UseSetting("ObjectStorage:Region", Region)
        .UseSetting("ObjectStorage:AccessKey", AccessKey)
        .UseSetting("ObjectStorage:SecretKey", SecretKey);

    /// <summary>Stops and removes the container, with what was stored.</summary>
    public ValueTask DisposeAsync() => container.DisposeAsync();
}
