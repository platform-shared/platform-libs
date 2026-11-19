using Amazon.S3;
using Amazon.S3.Model;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NUnit.Framework;
using Platform.Shared.Storage;
using Platform.Shared.Testing;

namespace Platform.Shared.IntegrationTests;

/// <summary>
/// The object storage module against a real S3-compatible storage (Garage, the platform's): the service's buckets made
/// at start, an object written and read back with its type and ETag, removal by prefix, the settings checked at start —
/// and why the SDK's default checksums are switched off.
/// </summary>
[TestFixture]
public sealed class ObjectStorageTests
{
    private const string Bucket = "platform-tests";

    private TestObjectStorage _storage = null!;
    private ServiceProvider _services = null!;

    private IObjectStorageClient Client => _services.GetRequiredService<IObjectStorageClient>();

    [OneTimeSetUp]
    public async Task StartStorage()
    {
        _storage = await TestObjectStorage.StartAsync();
        _services = await StartServiceAsync(Settings());
    }

    [OneTimeTearDown]
    public async Task StopStorage()
    {
        await _services.DisposeAsync();
        await _storage.DisposeAsync();
    }

    [Test]
    public async Task Start_creates_the_services_bucket_and_a_second_start_finds_it()
    {
        TestLog.Arrange("the first start made the bucket; a second instance of the service starts");
        await using var second = await StartServiceAsync(Settings());

        TestLog.Act("write into the bucket through the second one");
        await using var content = new MemoryStream([1, 2, 3]);
        await second.GetRequiredService<IObjectStorageClient>().PutObjectAsync(Bucket, $"start/{Guid.NewGuid():N}", content, "application/octet-stream");

        TestLog.Assert("the object is there");
        (await Client.DeletePrefixAsync(Bucket, "start/")).Should().Be(1);
    }

    [Test]
    public async Task Put_then_get_returns_the_bytes_with_their_type_and_etag()
    {
        TestLog.Arrange("an image-like payload");
        var key = $"objects/{Guid.NewGuid():N}.webp";
        byte[] bytes = [0x52, 0x49, 0x46, 0x46, 9, 8, 7, 6];

        TestLog.Act("write it, read it back");
        await using (var content = new MemoryStream(bytes))
        {
            await Client.PutObjectAsync(Bucket, key, content, "image/webp");
        }
        using var stored = await Client.GetObjectAsync(Bucket, key);

        TestLog.Assert("the same bytes, the type it was written with, an ETag");
        stored.Should().NotBeNull();
        using var copy = new MemoryStream();
        await stored!.Content.CopyToAsync(copy);
        copy.ToArray().Should().Equal(bytes);
        stored.ContentType.Should().Be("image/webp");
        stored.Length.Should().Be(bytes.Length);
        stored.ETag.Should().NotBeNullOrWhiteSpace();
    }

    [Test]
    public async Task Get_of_a_missing_object_is_null() =>
        (await Client.GetObjectAsync(Bucket, $"missing/{Guid.NewGuid():N}")).Should().BeNull();

    [Test]
    public async Task DeletePrefix_removes_only_that_prefix()
    {
        TestLog.Arrange("two objects under one prefix, one under another");
        var run = Guid.NewGuid().ToString("N");
        foreach (var key in new[] { $"{run}/a/1", $"{run}/a/2", $"{run}/b/1" })
        {
            await using var content = new MemoryStream([1]);
            await Client.PutObjectAsync(Bucket, key, content, "application/octet-stream");
        }

        TestLog.Act("remove the first prefix");
        var removed = await Client.DeletePrefixAsync(Bucket, $"{run}/a/");

        TestLog.Assert("two removed, the other prefix kept");
        removed.Should().Be(2);
        (await Client.ObjectExistsAsync(Bucket, $"{run}/a/1")).Should().BeFalse();
        (await Client.ObjectExistsAsync(Bucket, $"{run}/b/1")).Should().BeTrue();
    }

    [Test]
    public async Task Settings_without_a_region_stop_the_start()
    {
        var settings = Settings();
        settings.Remove("ObjectStorage:Region");
        await using var services = Build(settings);

        var start = () => services.GetRequiredService<IOptions<ObjectStorageOptions>>().Value;

        start.Should().Throw<OptionsValidationException>().WithMessage("*ObjectStorage:Region*");
    }

    [Test]
    public async Task The_sdks_default_checksums_are_refused_by_the_storage()
    {
        TestLog.Arrange("a client with the SDK's defaults, not the platform's");
        using var defaults = new AmazonS3Client(TestObjectStorage.AccessKey, TestObjectStorage.SecretKey, new AmazonS3Config
        {
            ServiceURL = _storage.ServiceUrl,
            AuthenticationRegion = TestObjectStorage.Region,
            ForcePathStyle = true,
        });

        TestLog.Act("write an object");
        var write = () => defaults.PutObjectAsync(new PutObjectRequest
        {
            BucketName = Bucket,
            Key = $"defaults/{Guid.NewGuid():N}",
            InputStream = new MemoryStream([1, 2, 3]),
        });

        TestLog.Assert("refused: the trailing checksum of a chunked body is not understood (the platform asks for none)");
        await write.Should().ThrowAsync<AmazonS3Exception>();
    }

    private Dictionary<string, string?> Settings() => new()
    {
        ["ObjectStorage:ServiceUrl"] = _storage.ServiceUrl,
        ["ObjectStorage:Region"] = TestObjectStorage.Region,
        ["ObjectStorage:AccessKey"] = TestObjectStorage.AccessKey,
        ["ObjectStorage:SecretKey"] = TestObjectStorage.SecretKey,
    };

    private static ServiceProvider Build(Dictionary<string, string?> settings)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        return new ServiceCollection().AddPlatformObjectStorage(configuration, Bucket).BuildServiceProvider();
    }

    private static async Task<ServiceProvider> StartServiceAsync(Dictionary<string, string?> settings)
    {
        var services = Build(settings);
        foreach (var hosted in services.GetServices<IHostedService>())
        {
            await hosted.StartAsync(CancellationToken.None);
        }

        return services;
    }
}
