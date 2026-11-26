using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using NUnit.Framework;
using Platform.Shared.Testing;
using Platform.Shared.Web;

namespace Platform.Shared.Tests.Web;

/// <summary>
/// Verifies <see cref="Platform.Shared.Web.VersionExtensions.MapPlatformVersion(Microsoft.AspNetCore.Builder.WebApplication, string)"/> exposes GET /version with
/// the expected payload, and that informational-version parsing splits the git commit.
/// </summary>
[TestFixture]
public class VersionEndpointTests
{
    [Test]
    public async Task Version_endpoint_returns_service_and_environment()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Staging" });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.AddPlatformTestLogging();
        await using var app = builder.Build();
        app.MapPlatformVersion("identity");
        await app.StartAsync();

        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
        var response = await client.GetAsync("/version");
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        body.GetProperty("service").GetString().Should().Be("identity");
        body.GetProperty("environment").GetString().Should().Be("Staging");
        body.GetProperty("version").GetString().Should().NotBeNullOrWhiteSpace();
    }

    [Test]
    public void FromAssembly_ShouldDescribeTheNamedBuild_WithItsBuildTime()
    {
        var assembly = typeof(VersionExtensions).Assembly;

        var info = PlatformVersionInfo.FromAssembly(assembly, "orders-service", "Staging");

        info.Service.Should().Be("orders-service");
        info.Environment.Should().Be("Staging");
        info.Version.Should().Be(VersionExtensions.ParseInformationalVersion(
            assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion).Version);
        info.BuildTimeUtc.Should().NotBeNull("the build time is the assembly's file time");
    }

    [TestCase("1.6.9+abc1234", "1.6.9", "abc1234")]
    [TestCase("1.6.9", "1.6.9", null)]
    [TestCase("", "0.0.0", null)]
    public void ParseInformationalVersion_splits_version_and_commit(
        string informational, string expectedVersion, string? expectedCommit)
    {
        var (version, commit) = VersionExtensions.ParseInformationalVersion(informational);

        version.Should().Be(expectedVersion);
        commit.Should().Be(expectedCommit);
    }
}
