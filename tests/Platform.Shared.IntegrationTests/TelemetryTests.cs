using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Platform.Shared.Infrastructure;
using Platform.Shared.Kernel.Abstractions;
using Platform.Shared.Testing;
using Platform.Shared.Web;

namespace Platform.Shared.IntegrationTests;

/// <summary>
/// A process wired the platform's way ships its spans and metrics to the receiver its environment names (OTLP over HTTP):
/// a request is a trace, its database command and its outgoing call spans of it; a probe is no trace, nor what it reads;
/// a call or a command made outside any work is no trace; the metrics carry the runtime's and the requests'. A receiver
/// that is no absolute http or https address stops the start, naming the key. The receiver here is a stand-in that keeps
/// what it is sent; OTLP's protobuf keeps its strings as they are, so a body is searched for them.
/// </summary>
[TestFixture]
public sealed class TelemetryTests
{
    private const string WorkCommand = "SELECT 'a command of the work'";
    private const string OutsideCommand = "SELECT 'a command outside any work'";

    [TestCase("")]
    [TestCase("otlp:4318")]
    [TestCase("/ingest/otlp")]
    public async Task AReceiver_ThatIsNoHttpAddress_ShouldStopTheStart_NamingTheKey(string endpoint)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Configuration[TelemetryOptions.EndpointKey] = endpoint;
        builder.Services.AddPlatformWeb();
        await using var app = builder.Build();

        var start = () => app.StartAsync();

        (await start.Should().ThrowAsync<Exception>()).Which.ToString().Should().Contain(TelemetryOptions.EndpointKey);
    }

    [Test]
    public async Task TheProcess_ShouldShipItsWorksSpans_AndItsMetrics_ButNoProbeAndNoCallOutsideWork()
    {
        using var receiver = new Receiver();
        var app = Process(receiver);
        var application = app.Environment.ApplicationName;
        await app.StartAsync();

        TestLog.Act("a request that reads the database and calls out, a probe, a call and a command outside any work");
        (await BrowserGetAsync(app.Urls.First(), "/work")).Should().Be(StatusCodes.Status204NoContent);
        (await BrowserGetAsync(app.Urls.First(), ProbePath)).Should().Be(StatusCodes.Status200OK);
        await app.Services.GetRequiredService<IHttpClientFactory>().CreateClient().GetAsync(receiver.Address + "/called-outside-work");
        await using (var scope = app.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<TestDbContext>().Database.ExecuteSqlRawAsync(OutsideCommand);
        }

        // Stopping the process flushes what its exporters hold.
        await app.StopAsync();
        await app.DisposeAsync();

        TestLog.Assert("the request's trace with its command and call, nothing of the probe or of the work's outside");
        var traces = receiver.Bodies("/ingest/otlp/v1/traces");
        traces.Should().Contain(body => body.Contains("/work"), "a request is a trace (the receiver was sent: {0})", receiver.Sent);
        traces.Should().Contain(body => body.Contains(WorkCommand), "the database's command is a span of the work that ran it");
        traces.Should().Contain(body => body.Contains("/called-in-work"), "an outgoing call is a span of the work that made it");
        traces.Should().Contain(body => body.Contains(application), "the spans name the process as its logs do");
        traces.Should().NotContain(body => body.Contains(ProbePath), "a probe is no trace");
        traces.Should().NotContain(body => body.Contains("SELECT 1"), "nor is what a probe reads");
        traces.Should().NotContain(body => body.Contains("/called-outside-work"), "a call outside any work is no trace");
        traces.Should().NotContain(body => body.Contains(OutsideCommand), "nor is a command outside any work");

        TestLog.Assert("the runtime's and the requests' metrics");
        var metrics = receiver.Bodies("/ingest/otlp/v1/metrics");
        metrics.Should().Contain(body => body.Contains("http.server.request.duration"));
        metrics.Should().Contain(body => body.Contains("dotnet.process.memory.working_set"));
    }

    private const string ProbePath = "/ready";

    /// <summary>
    /// A request as a browser makes it, with no trace context of its own — over a bare socket: an <see cref="HttpClient"/>
    /// of this test would be instrumented by the process's tracing, which listens across the whole test process, and would
    /// hand the request its own trace context — a call outside any work, not recorded.
    /// </summary>
    private static async Task<int> BrowserGetAsync(string address, string path)
    {
        var uri = new Uri(address);
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(uri.Host, uri.Port);
        await using var stream = tcp.GetStream();
        await stream.WriteAsync(Encoding.ASCII.GetBytes($"GET {path} HTTP/1.1\r\nHost: {uri.Authority}\r\nConnection: close\r\n\r\n"));
        using var reader = new StreamReader(stream, Encoding.ASCII);
        var statusLine = await reader.ReadLineAsync() ?? string.Empty;
        return int.Parse(statusLine.Split(' ')[1], CultureInfo.InvariantCulture);
    }

    private static WebApplication Process(Receiver receiver)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.AddPlatformTestLogging();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Default"] = IntegrationTestFixture.ConnectionString,
            [TelemetryOptions.EndpointKey] = receiver.Address + "/ingest/otlp"
        });
        builder.Services.AddPlatformInfrastructure();
        builder.Services.AddScoped<ICurrentUserProvider>(_ => new StubCurrentUser(null));
        builder.Services.AddPlatformDbContext<TestDbContext>(builder.Configuration);
        builder.Services.AddHttpClient();
        builder.Services.AddPlatformWeb();

        var app = builder.Build();
        app.UsePlatformWeb();
        app.MapGet("/work", async (TestDbContext db, IHttpClientFactory http) =>
        {
            await db.Database.ExecuteSqlRawAsync(WorkCommand);
            await http.CreateClient().GetAsync(receiver.Address + "/called-in-work");
            return TypedResults.NoContent();
        });
        return app;
    }

    /// <summary>
    /// An HTTP server in the place of an OTLP receiver: it answers every request and keeps its body by path. Not ASP.NET
    /// Core: the process's tracing listens to that source in this whole test process, and would trace the receiver too.
    /// </summary>
    private sealed class Receiver : IDisposable
    {
        private readonly HttpListener _listener = new();
        private readonly ConcurrentQueue<(string Path, string Body)> _received = new();

        public Receiver()
        {
            Address = $"http://localhost:{FreePort()}";
            _listener.Prefixes.Add(Address + "/");
            _listener.Start();
            _ = Task.Run(AnswerAsync);
        }

        public string Address { get; }

        public List<string> Bodies(string path) => _received.Where(r => r.Path == path).Select(r => r.Body).ToList();

        public string Sent => string.Join(", ", _received.Select(r => $"{r.Path} ({r.Body.Length} chars)"));

        public void Dispose() => _listener.Close();

        private async Task AnswerAsync()
        {
            while (_listener.IsListening)
            {
                HttpListenerContext context;
                try
                {
                    context = await _listener.GetContextAsync();
                }
                catch (Exception exception) when (exception is HttpListenerException or ObjectDisposedException)
                {
                    return;
                }

                using var body = new MemoryStream();
                await context.Request.InputStream.CopyToAsync(body);
                _received.Enqueue((context.Request.Url!.AbsolutePath, Encoding.UTF8.GetString(body.ToArray())));
                context.Response.StatusCode = (int)HttpStatusCode.OK;
                context.Response.Close();
            }
        }

        private static int FreePort()
        {
            using var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            return ((IPEndPoint)probe.LocalEndpoint).Port;
        }
    }
}
