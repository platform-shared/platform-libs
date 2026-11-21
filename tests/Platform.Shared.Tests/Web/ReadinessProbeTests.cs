using System.Net;
using System.Net.Sockets;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using Platform.Shared.Testing;
using Platform.Shared.Web;

namespace Platform.Shared.Tests.Web;

/// <summary>
/// <see cref="ReadinessProbe"/>: a container's health check runs the service with <c>--healthcheck</c>, and that
/// process asks the running one's <c>/ready</c> over a real socket — 0 while it serves (ready or degraded), 1 when it is
/// unready, unreachable or too slow.
/// </summary>
[TestFixture]
public sealed class ReadinessProbeTests
{
    private WebApplication _app = null!;
    private Uri _ready = null!;
    private static HealthStatus _dependency = HealthStatus.Healthy;

    [OneTimeSetUp]
    public async Task OneTimeSetUp()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Development" });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.AddPlatformTestLogging();
        builder.Services.AddPlatformJson();
        builder.Services.AddPlatformWeb();
        builder.Services.AddHealthChecks().AddCheck("dependency", () => new HealthCheckResult(_dependency));

        _app = builder.Build();
        _app.UsePlatformWeb();
        _app.MapGet("/slow", async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(2));
            return Results.Ok();
        });

        await _app.StartAsync();
        _ready = new Uri(new Uri(_app.Urls.First()), "/ready");
    }

    [OneTimeTearDown]
    public async Task OneTimeTearDown() => await _app.DisposeAsync();

    [TearDown]
    public void TearDown() => _dependency = HealthStatus.Healthy;

    [Test]
    public async Task WithoutTheFlag_ShouldLetTheProcessStart()
    {
        var exitCode = await ReadinessProbe.RunIfAskedAsync(["--urls", "http://127.0.0.1:0"]);

        exitCode.Should().BeNull();
    }

    [TestCase(HealthStatus.Healthy, 0)]
    [TestCase(HealthStatus.Degraded, 0)]
    [TestCase(HealthStatus.Unhealthy, 1)]
    public async Task Probe_ShouldPass_WhileTheProcessServes(HealthStatus dependency, int expected)
    {
        _dependency = dependency;

        var exitCode = await ReadinessProbe.ProbeAsync(_ready);

        exitCode.Should().Be(expected);
    }

    [Test]
    public async Task Probe_WithNobodyListening_ShouldFail()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();

        var exitCode = await ReadinessProbe.ProbeAsync(new Uri($"http://127.0.0.1:{port}/ready"));

        exitCode.Should().Be(1);
    }

    [Test]
    public async Task Probe_OfAnAnswerSlowerThanItsTimeout_ShouldFail()
    {
        var exitCode = await ReadinessProbe.ProbeAsync(new Uri(_ready, "/slow"), TimeSpan.FromMilliseconds(200));

        exitCode.Should().Be(1);
    }

    [TestCase(null, null, 5000)]
    [TestCase(null, "8080", 8080)]
    [TestCase(null, "8080;8081", 8080)]
    [TestCase("http://+:8081;https://+:8443", "8080", 8081)]
    [TestCase("https://+:8443;http://*:9000", null, 9000)]
    [TestCase("http://localhost", null, 80)]
    public void ReadyAddress_ShouldBeThePortKestrelListensOn_OnTheLoopback(string? urls, string? httpPorts, int port)
    {
        var address = ReadinessProbe.ReadyAddress(urls, httpPorts);

        address.Should().Be(new Uri($"http://127.0.0.1:{port}/ready"));
    }
}
