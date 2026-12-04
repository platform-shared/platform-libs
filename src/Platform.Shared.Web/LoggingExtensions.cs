using System.Globalization;
using System.Reflection;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Platform.Shared.Kernel.Diagnostics;
using Serilog;
using Serilog.Events;
using Serilog.Extensions.Logging;

namespace Platform.Shared.Web;

/// <summary>A platform process's logs: the logger of its start, Serilog as its logging's provider, the request log.</summary>
public static class LoggingExtensions
{
    /// <summary>
    /// The address of the Seq server a deployment ships its logs to: the sink named <c>Seq</c> under
    /// <c>Serilog:WriteTo</c>, which the deployment's environment adds beside the sinks of <c>appsettings.json</c>.
    /// </summary>
    public const string SeqServerUrlKey = "Serilog:WriteTo:Seq:Args:serverUrl";

    // The Seq sink's own section: present, it names the sink.
    private const string SeqSinkSection = "Serilog:WriteTo:Seq";

    /// <summary>
    /// The request log's category — the source of its lines, and its name in <c>Logging:LogLevel</c>, which decides its
    /// level as any category's.
    /// </summary>
    public const string RequestLogCategory = "Serilog.AspNetCore.RequestLoggingMiddleware";

    /// <summary>
    /// The logger of the start, before the host is built: the console alone, from Information — it catches the earliest
    /// failures. Called once, first in Program.cs, before <c>WebApplication.CreateBuilder</c>.
    /// </summary>
    public static void ConfigurePlatformBootstrapLogger()
    {
        // Before the host is built there is no environment to name the application: the entry assembly does.
        var applicationName = Assembly.GetEntryAssembly()?.GetName().Name ?? "unknown";

        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Information()
            .MinimumLevel.Override("Microsoft.AspNetCore", LogEventLevel.Warning)
            .Enrich.FromLogContext()
            .Enrich.WithProperty("Application", applicationName)
            .WriteTo.Console(
                outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] {Application} {Message:lj}{NewLine}{Exception}",
                formatProvider: CultureInfo.InvariantCulture)
            .CreateBootstrapLogger();
    }

    /// <summary>
    /// Serilog as the provider of the process's logging, reading the configuration and the services.
    /// <list type="bullet">
    /// <item>The levels are <c>Logging:LogLevel</c>'s alone; Serilog writes what it is handed (sinks, template, enrichers).
    /// Unless the section names them, <c>Microsoft.AspNetCore</c>, <c>Microsoft.EntityFrameworkCore</c> (every SQL
    /// command at Information) and <c>System.Net.Http.HttpClient</c> (four lines for each outgoing request, its address
    /// among them) start at Warning.</item>
    /// <item>A <c>[LoggerMessage]</c> parameter marked with a data classification (<c>[PersonalData]</c>) is written as
    /// <see cref="MaskingRedactor.Mask"/>, in the message and the property alike; a plain parameter is not. Only the
    /// logging factory redacts, which is why Serilog is its provider, not the factory.</item>
    /// <item>The logs go to Seq where the configuration names the sink (<c>Serilog:WriteTo:Seq</c> — a deployment's
    /// environment adds it), at an absolute http or https address (<see cref="SeqServerUrlKey"/>).</item>
    /// </list>
    /// </summary>
    /// <exception cref="InvalidOperationException">When the configuration names the Seq sink without an absolute http or https address.</exception>
    public static WebApplicationBuilder UsePlatformSerilog(this WebApplicationBuilder builder)
    {
        // A sink without an address would lose every line in silence, and the loss would show only when they are needed.
        if (builder.Configuration.GetSection(SeqSinkSection).Exists() && !IsHttpAddress(builder.Configuration[SeqServerUrlKey]))
        {
            throw new InvalidOperationException(
                $"{SeqServerUrlKey} must be the absolute http or https address of the Seq server that collects the logs, as {SeqSinkSection} names the sink.");
        }

        // Verbose comes after ReadFrom.Configuration, so a leftover Serilog:MinimumLevel cannot filter a second time what
        // Logging:LogLevel already let through.
        builder.Host.UseSerilog((ctx, services, cfg) => cfg
            .ReadFrom.Configuration(ctx.Configuration)
            .ReadFrom.Services(services)
            .Enrich.FromLogContext()
            .Enrich.WithProperty("Application", builder.Environment.ApplicationName)
            .Enrich.With(new PlatformLogEnricher(services.GetRequiredService<IHttpContextAccessor>()))
            .MinimumLevel.Verbose());

        builder.Logging.ClearProviders();
        builder.Services.AddSingleton<ILoggerProvider>(services =>
            new SerilogLoggerProvider(services.GetRequiredService<Serilog.ILogger>()));

        foreach (var chatty in ChattyCategories)
        {
            if (builder.Configuration[$"Logging:LogLevel:{chatty}"] is null)
            {
                builder.Logging.AddFilter(chatty, LogLevel.Warning);
            }
        }

        builder.Services.AddRedaction(redaction => redaction.SetFallbackRedactor<MaskingRedactor>());
        builder.Logging.EnableRedaction();

        return builder;
    }

    /// <summary>The framework categories that start at Warning unless <c>Logging:LogLevel</c> names them.</summary>
    private static readonly string[] ChattyCategories =
        ["Microsoft.AspNetCore", "Microsoft.EntityFrameworkCore", "System.Net.Http.HttpClient"];

    /// <summary>Whether a configured value is an absolute http or https address.</summary>
    internal static bool IsHttpAddress(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var address)
        && (address.Scheme == Uri.UriSchemeHttp || address.Scheme == Uri.UriSchemeHttps);

    /// <summary>
    /// One line per request — its method, path, status, time and the client's address: Information; slower than
    /// <c>SlowRequests:Threshold</c>, a Warning; a 5xx or an exception, an Error; a platform probe that answers, Debug. A
    /// line is written only at a level <c>Logging:LogLevel</c> lets through for <see cref="RequestLogCategory"/> (its own
    /// name, else the default). Called after <c>UsePlatformSerilog</c>, before the endpoints are mapped.
    /// </summary>
    public static WebApplication UsePlatformRequestLogging(this WebApplication app)
    {
        var slow = app.Services.GetRequiredService<IOptions<SlowRequestOptions>>().Value.Threshold.TotalMilliseconds;

        // The request log writes to a Serilog logger, past the logging factory whose filter is Logging:LogLevel; this one
        // lets through only the levels the factory has on for the request log's category. It writes to the application's
        // logger, not the static Log.Logger, which is the application's only after a bootstrap logger is reloaded.
        var category = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger(RequestLogCategory);
        var requestLog = new LoggerConfiguration()
            .MinimumLevel.Verbose()
            .Filter.ByIncludingOnly(line => category.IsEnabled(LevelConvert.ToExtensionsLevel(line.Level)))
            .WriteTo.Logger(app.Services.GetRequiredService<Serilog.ILogger>())
            .CreateLogger();
        app.Lifetime.ApplicationStopped.Register(requestLog.Dispose);

        app.UseSerilogRequestLogging(options =>
        {
            options.Logger = requestLog;
            options.MessageTemplate =
                "HTTP {RequestMethod} {RequestPath} responded {StatusCode} in {Elapsed:0.000} ms";
            options.GetLevel = (httpContext, elapsedMs, exception) =>
                exception is not null || httpContext.Response.StatusCode >= StatusCodes.Status500InternalServerError
                    ? LogEventLevel.Error
                    : elapsedMs > slow ? LogEventLevel.Warning
                    : httpContext.GetEndpoint()?.Metadata.GetMetadata<ProbeEndpoint>() is not null ? LogEventLevel.Debug
                    : LogEventLevel.Information;
            options.EnrichDiagnosticContext = (diagnosticContext, httpContext) =>
            {
                diagnosticContext.Set("ClientIp", httpContext.Connection.RemoteIpAddress?.ToString());
                diagnosticContext.Set("RequestHost", httpContext.Request.Host.Value);
            };
        });

        return app;
    }
}
