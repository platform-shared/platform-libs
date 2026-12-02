using System.Globalization;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using Platform.Shared.Testing;
using Platform.Shared.Web;
using Serilog.Core;
using Serilog.Events;

namespace Platform.Shared.Tests.Web;

/// <summary>
/// The levels of the platform logging as Serilog receives them: the standard <c>Logging:LogLevel</c> decides them, and
/// only it; the framework's chatty categories start at Warning unless that section names them; the request log writes a
/// request as Information, a slow one as a Warning and a 5xx as an Error.
/// </summary>
[TestFixture]
public sealed class LogLevelTests
{
    [Test]
    public async Task TheLevels_ShouldBeTheLoggingLogLevelSections_AndOnlyIts()
    {
        var capture = new CapturingSink();
        await using var app = Build(capture, new()
        {
            ["Logging:LogLevel:Default"] = "Warning",
            ["Logging:LogLevel:Verbose.Area"] = "Debug",
            // Left over from when Serilog decided: it no longer filters anything.
            ["Serilog:MinimumLevel"] = "Error"
        });
        var factory = app.Services.GetRequiredService<ILoggerFactory>();

        factory.CreateLogger("Quiet.Area").LogInformation("Below the default");
        factory.CreateLogger("Verbose.Area").LogDebug("Named down to Debug");
        factory.CreateLogger("Quiet.Area").LogWarning("At the default");

        Rendered(capture).Should().Contain(["Named down to Debug", "At the default"]).And.NotContain("Below the default");
    }

    [Test]
    public async Task TheFrameworksChattyCategories_ShouldStartAtWarning_UnlessTheSectionNamesThem()
    {
        var quiet = new CapturingSink();
        await using (var app = Build(quiet, []))
        {
            Log(app, "Microsoft.EntityFrameworkCore.Database.Command", "Executed a command");
            Log(app, "Microsoft.AspNetCore.Routing", "Matched an endpoint");
            // The client factory's lines: four for each outgoing request, its address among them.
            Log(app, "System.Net.Http.HttpClient.Default.LogicalHandler", "Sent a request");
        }

        var named = new CapturingSink();
        await using (var app = Build(named, new() { ["Logging:LogLevel:Microsoft.EntityFrameworkCore"] = "Information" }))
        {
            Log(app, "Microsoft.EntityFrameworkCore.Database.Command", "Executed a command");
        }

        Rendered(quiet).Should().NotContain(["Executed a command", "Matched an endpoint", "Sent a request"]);
        Rendered(named).Should().Contain("Executed a command");

        static void Log(WebApplication app, string category, string message)
            => app.Services.GetRequiredService<ILoggerFactory>().CreateLogger(category).LogInformation(message);
    }

    // Only the slow case runs under a short threshold: on a cold runner any first request may take tens of milliseconds,
    // which a threshold of 50 ms would read as slow.
    [TestCase("/fast", LogEventLevel.Information, "00:01:00")]
    [TestCase("/slow", LogEventLevel.Warning, "00:00:00.05")]
    [TestCase("/broken", LogEventLevel.Error, "00:01:00")]
    // A probe that answers is a container's health check twice a minute: below Information, so it does not flood the log.
    [TestCase("/health", LogEventLevel.Debug, "00:01:00")]
    [TestCase("/ready", LogEventLevel.Debug, "00:01:00")]
    public async Task TheRequestLog_ShouldWriteARequestAtItsLevel(string path, LogEventLevel level, string slowThreshold)
    {
        var capture = new CapturingSink();
        await using var app = Build(
            capture, new() { ["SlowRequests:Threshold"] = slowThreshold, ["Logging:LogLevel:Default"] = "Debug" }, web: true);
        app.UsePlatformRequestLogging();
        app.MapPlatformHealthChecks();
        app.MapGet("/fast", () => Results.Ok());
        app.MapGet("/slow", async () =>
        {
            await Task.Delay(TimeSpan.FromMilliseconds(200));
            return Results.Ok();
        });
        app.MapGet("/broken", () => Results.StatusCode(StatusCodes.Status500InternalServerError));
        await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

        await client.GetAsync(path);
        await app.StopAsync();

        capture.Events.Should().ContainSingle(e => e.MessageTemplate.Text.StartsWith("HTTP "),
                "Serilog received: {0}", string.Join(" | ", capture.Events.Select(e => e.MessageTemplate.Text)))
            .Which.Level.Should().Be(level);
    }

    // The request log obeys Logging:LogLevel as any category does — its own name, else the default: at the default of
    // Information a probe that answers (Debug) is not written, an ordinary request is; with the request log's category
    // at Warning, only what is worse is.
    [TestCase(null, "/health", false)]
    [TestCase(null, "/fast", true)]
    [TestCase("Warning", "/fast", false)]
    [TestCase("Warning", "/broken", true)]
    public async Task TheRequestLog_ShouldWriteOnlyWhatLoggingLogLevelLetsThrough(string? ownLevel, string path, bool written)
    {
        var capture = new CapturingSink();
        var settings = new Dictionary<string, string?> { ["Logging:LogLevel:Default"] = "Information" };
        if (ownLevel is not null)
        {
            settings[$"Logging:LogLevel:{LoggingExtensions.RequestLogCategory}"] = ownLevel;
        }

        await using var app = Build(capture, settings, web: true);
        app.UsePlatformRequestLogging();
        app.MapPlatformHealthChecks();
        app.MapGet("/fast", () => Results.Ok());
        app.MapGet("/broken", () => Results.StatusCode(StatusCodes.Status500InternalServerError));
        await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

        await client.GetAsync(path);
        await app.StopAsync();

        var lines = capture.Events.Where(e => e.MessageTemplate.Text.StartsWith("HTTP ", StringComparison.Ordinal)).ToList();
        lines.Should().HaveCount(written ? 1 : 0);
        // The category the section names is the one the lines carry.
        lines.Should().NotContain(e => e.Properties["SourceContext"].ToString() != $"\"{LoggingExtensions.RequestLogCategory}\"");
    }

    // A body past the limit is the client's fault: the error handler, under the request log, answers 413, and the log
    // writes the request as the 413 it was — not a 500, not an Error, no exception (a form read, as an upload reads it).
    [Test]
    public async Task ABodyPastTheLimit_ShouldBeLoggedAsThe413ItWas_NotAsAFailure()
    {
        var capture = new CapturingSink();
        await using var app = Build(capture, new() { ["Logging:LogLevel:Default"] = "Information" }, web: true);
        app.UsePlatformRequestLogging();
        app.UsePlatformWeb();
        app.MapPost("/upload", async (HttpRequest request) =>
        {
            await request.ReadFormAsync();
            return Results.Ok();
        });
        await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
        using var form = new MultipartFormDataContent
        {
            { new ByteArrayContent(new byte[RequestLimits.DefaultBodyBytes + 1024]), "file", "upload.bin" },
        };

        using var response = await client.PostAsync("/upload", form);
        await app.StopAsync();

        response.StatusCode.Should().Be(System.Net.HttpStatusCode.RequestEntityTooLarge);
        var line = capture.Events.Should().ContainSingle(e => e.MessageTemplate.Text.StartsWith("HTTP ", StringComparison.Ordinal),
            "Serilog received: {0}", string.Join(" | ", capture.Events.Select(e => e.RenderMessage(CultureInfo.InvariantCulture)))).Subject;
        line.Properties["StatusCode"].ToString().Should().Be("413");
        line.Level.Should().Be(LogEventLevel.Information);
        line.Exception.Should().BeNull();
    }

    // A request that fails leaves two Error lines and one stack: the error handler's (with the exception) and the request
    // log's (its status, no exception) — not a third from the framework's exception middleware, which the handler
    // answered for.
    [Test]
    public async Task AFailedRequest_ShouldLeaveOneStack_AndTwoErrorLines()
    {
        var capture = new CapturingSink();
        await using var app = Build(capture, new() { ["Logging:LogLevel:Default"] = "Information" }, web: true);
        app.UsePlatformRequestLogging();
        app.UsePlatformWeb();
        app.MapGet("/fails", IResult () => throw new InvalidOperationException("a fault of the server's own"));
        await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

        using var response = await client.GetAsync("/fails");
        await app.StopAsync();

        response.StatusCode.Should().Be(System.Net.HttpStatusCode.InternalServerError);
        var errors = capture.Events.Where(e => e.Level >= LogEventLevel.Error).ToList();
        var seen = string.Join(" | ", errors.Select(e => $"{e.Properties.GetValueOrDefault("SourceContext")} (exception: {e.Exception is not null})"));
        errors.Should().HaveCount(2, "Serilog received at Error: {0}", seen);
        errors.Count(e => e.Exception is not null).Should().Be(1, "the stack is written once: {0}", seen);
        errors.Should().ContainSingle(e => e.MessageTemplate.Text.StartsWith("HTTP ", StringComparison.Ordinal) && e.Exception == null);
    }

    // A value the framework cannot bind is the client's own text: no line carries it at any level — the error handler names
    // the parameter, and the framework's own binding category, let through to Trace here, writes nothing past the exception
    // it throws in its place.
    [Test]
    public async Task AValueThatCannotBeBound_ShouldReachNoLine_AtAnyLevel()
    {
        const string clientText = "the-clients-own-text";
        var capture = new CapturingSink();
        await using var app = Build(capture, new()
        {
            ["Logging:LogLevel:Default"] = "Trace",
            ["Logging:LogLevel:Microsoft.AspNetCore.Http"] = "Trace"
        }, web: true);
        app.UsePlatformRequestLogging();
        app.UsePlatformWeb();
        app.MapGet("/bind", (Guid id) => Results.Ok(id));
        await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

        using var response = await client.GetAsync($"/bind?id={clientText}");
        await app.StopAsync();

        response.StatusCode.Should().Be(System.Net.HttpStatusCode.BadRequest);
        capture.Events
            .Where(e => e.RenderMessage(CultureInfo.InvariantCulture).Contains(clientText, StringComparison.Ordinal)
                        || e.Properties.Values.Any(value => value.ToString().Contains(clientText, StringComparison.Ordinal))
                        || e.Exception?.ToString().Contains(clientText, StringComparison.Ordinal) == true)
            .Select(e => $"{e.Properties.GetValueOrDefault("SourceContext")}: {e.RenderMessage(CultureInfo.InvariantCulture)}")
            .ShouldBeNone();
    }

    private static IEnumerable<string> Rendered(CapturingSink capture) => capture.Events.Select(e => e.RenderMessage(CultureInfo.InvariantCulture));

    private static WebApplication Build(CapturingSink capture, Dictionary<string, string?> settings, bool web = false)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.Configuration.AddInMemoryCollection(settings);
        if (web)
        {
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddPlatformWeb();
        }
        else
        {
            builder.Services.AddHttpContextAccessor();
        }

        builder.Services.AddSingleton<ILogEventSink>(capture);
        builder.UsePlatformSerilog();
        return builder.Build();
    }
}
