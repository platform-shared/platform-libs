using System.Collections.Concurrent;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using Platform.Shared.Testing;
using Platform.Shared.Web;

namespace Platform.Shared.Tests.Web;

/// <summary>
/// A deployment ships its logs to Seq: in Production the address of the Seq sink is required, and without it the start
/// stops, naming the key; elsewhere the sink is optional. The sink the environment adds beside the sinks the settings name
/// ships the lines.
/// </summary>
[TestFixture]
public sealed class SeqSinkTests
{
    [TestCase(null)]
    [TestCase("")]
    [TestCase("seq:5341")]
    [TestCase("/ingest")]
    public void Production_WithoutTheSeqAddress_ShouldStopTheStart_NamingTheKey(string? address)
    {
        var use = () => Builder(Environments.Production, address).UsePlatformSerilog();

        use.Should().Throw<InvalidOperationException>().Which.Message.Should().Contain(LoggingExtensions.SeqServerUrlKey);
    }

    [TestCase("Development")]
    [TestCase("Testing")]
    public void ElsewhereThanProduction_TheSeqSink_ShouldBeOptional(string environment)
    {
        var use = () => Builder(environment, address: null).UsePlatformSerilog();

        use.Should().NotThrow();
    }

    [Test]
    public async Task TheSeqSinkOfTheEnvironment_ShouldShipTheLines()
    {
        await using var seq = await SeqStandIn.StartAsync();
        var builder = Builder(Environments.Production, seq.Address);
        builder.Services.AddHttpContextAccessor();
        builder.UsePlatformSerilog();
        await using var app = builder.Build();

        app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Probe").LogWarning("A line for Seq");

        (await Eventually.TrueAsync(() => seq.Received.Any(body => body.Contains("A line for Seq")), TimeSpan.FromSeconds(10)))
            .Should().BeTrue("the Seq sink posts its batches to the server");
    }

    private static WebApplicationBuilder Builder(string environment, string? address)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = environment });

        // The settings name the console, as a service's appsettings.json does; the environment adds Seq beside it.
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["Serilog:WriteTo:Console:Name"] = "Console" });
        if (address is not null)
        {
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Serilog:WriteTo:Seq:Name"] = "Seq",
                [LoggingExtensions.SeqServerUrlKey] = address
            });
        }

        return builder;
    }

    /// <summary>An HTTP server in the place of Seq: it accepts every post and keeps its body.</summary>
    private sealed class SeqStandIn(WebApplication app, ConcurrentQueue<string> received) : IAsyncDisposable
    {
        public string Address => app.Urls.First();

        public IReadOnlyCollection<string> Received => received;

        public static async Task<SeqStandIn> StartAsync()
        {
            var builder = WebApplication.CreateSlimBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Logging.ClearProviders();
            var app = builder.Build();
            var received = new ConcurrentQueue<string>();
            app.MapPost("/{**path}", async (HttpRequest request) =>
            {
                using var reader = new StreamReader(request.Body);
                received.Enqueue(await reader.ReadToEndAsync());
                return Results.StatusCode(StatusCodes.Status201Created);
            });
            await app.StartAsync();
            return new SeqStandIn(app, received);
        }

        public ValueTask DisposeAsync() => app.DisposeAsync();
    }
}
