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

/// <summary>
/// Standard Serilog bootstrap + host configuration. Keeps Program.cs thin: services
/// call <c>ConfigurePlatformBootstrapLogger()</c> and <c>UsePlatformSerilog()</c>
/// instead of inlining the bootstrap logger and <c>UseSerilog</c> wiring.
/// </summary>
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
    /// Creates the bootstrap logger (used before the host is built). Call this once
    /// at the top of Program.cs, before <c>WebApplication.CreateBuilder</c>.
    /// </summary>
    public static void ConfigurePlatformBootstrapLogger()
    {
        // The bootstrap logger runs before the host is built: no DI, no Seq sink, no
        // builder.Environment. It only writes to Console and captures the earliest
        // startup failures. The application name is taken from the entry assembly
        // (static, no DI needed).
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
    /// Registers Serilog on the host, reading configuration and services, and masks classified data in every log line.
    /// <list type="bullet">
    /// <item>A <c>[LoggerMessage]</c> parameter marked with a data classification (<c>[PersonalData]</c>, from
    /// <c>Platform.Shared.Infrastructure</c>) reaches the logs as <see cref="MaskingRedactor.Mask"/>, in the message and
    /// in the property alike. Only such parameters are masked: a plain <c>LogInformation("… {Email}", email)</c> is not.</item>
    /// <item>Serilog is the provider of the Microsoft.Extensions.Logging factory, not the factory itself: only that factory
    /// redacts — with Serilog as the factory, the redacting factory would hand Serilog nothing at all.</item>
    /// <item>The levels are the standard <c>Logging:LogLevel</c> section's, and only its: Serilog passes every level it is
    /// handed and decides where and how lines are written (sinks, template, enrichers). Unless the section names them, the
    /// framework's chatty categories — <c>Microsoft.AspNetCore</c>, <c>Microsoft.EntityFrameworkCore</c> (every SQL
    /// command at Information) — start at Warning.</item>
    /// <item>Where the lines go is the configuration's: the logs go to Seq when it names the sink (<c>Serilog:WriteTo:Seq</c>,
    /// a deployment's environment adds it), and then the sink's address (<see cref="SeqServerUrlKey"/>) must be an absolute
    /// http or https one.</item>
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

        // Builds the logger from configuration and services, freezes the bootstrap logger, and registers the
        // diagnostic context request logging writes to. Verbose comes AFTER ReadFrom.Configuration, so a leftover
        // Serilog:MinimumLevel cannot filter a second time what Logging:LogLevel already let through.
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
    private static readonly string[] ChattyCategories = ["Microsoft.AspNetCore", "Microsoft.EntityFrameworkCore"];

    private static bool IsHttpAddress(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var address)
        && (address.Scheme == Uri.UriSchemeHttp || address.Scheme == Uri.UriSchemeHttps);

    /// <summary>
    /// Adds Serilog request logging (method, path, status, elapsed, client IP) with
    /// the trace correlation properties from <see cref="PlatformLogEnricher"/>: one line per request — Information, a
    /// Warning when it took longer than <c>SlowRequests:Threshold</c>, an Error for a 5xx or an exception; a probe of the
    /// platform's (<c>/health</c>, <c>/ready</c>) that answers is Debug. A line is written only at a level
    /// <c>Logging:LogLevel</c> lets through for <see cref="RequestLogCategory"/> (its own name, else the default) — at the
    /// default of Information, no probe that answers.
    /// Call after <c>UsePlatformSerilog</c> and before endpoint mapping.
    /// </summary>
    public static WebApplication UsePlatformRequestLogging(this WebApplication app)
    {
        var slow = app.Services.GetRequiredService<IOptions<SlowRequestOptions>>().Value.Threshold.TotalMilliseconds;

        // The request log writes to a Serilog logger, past the logger factory whose filter is Logging:LogLevel; this one
        // lets through only the levels the factory has on for the request log's category. The application's logger
        // receives them, not the static one: the static Log.Logger is the application's only after a bootstrap logger
        // was reloaded — Serilog is a provider here, not the factory that used to set it.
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
