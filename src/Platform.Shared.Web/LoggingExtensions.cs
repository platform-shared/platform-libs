using System.Reflection;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Compliance.Redaction;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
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
            .WriteTo.Console(outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] {Application} {Message:lj}{NewLine}{Exception}")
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
    /// <item>Serilog alone decides the levels (its <c>MinimumLevel</c> and overrides): the provider passes every level
    /// on, whatever a <c>Logging:LogLevel</c> section says.</item>
    /// </list>
    /// </summary>
    public static WebApplicationBuilder UsePlatformSerilog(this WebApplicationBuilder builder)
    {
        // Builds the logger from configuration and services, freezes the bootstrap logger, and registers the
        // diagnostic context request logging writes to.
        builder.Host.UseSerilog((ctx, services, cfg) => cfg
            .ReadFrom.Configuration(ctx.Configuration)
            .ReadFrom.Services(services)
            .Enrich.FromLogContext()
            .Enrich.WithProperty("Application", builder.Environment.ApplicationName)
            .Enrich.With(new PlatformLogEnricher(services.GetRequiredService<IHttpContextAccessor>()))
            // Must come AFTER ReadFrom.Configuration, otherwise the config's global
            // MinimumLevel (Information) resets these overrides.
            .MinimumLevel.Override("Microsoft.EntityFrameworkCore", LogEventLevel.Warning)
            .MinimumLevel.Override("Microsoft.AspNetCore", LogEventLevel.Warning));

        builder.Logging.ClearProviders();
        builder.Services.AddSingleton<ILoggerProvider>(services =>
            new SerilogLoggerProvider(services.GetRequiredService<Serilog.ILogger>()));
        builder.Logging.AddFilter<SerilogLoggerProvider>(null, LogLevel.Trace);

        builder.Services.AddRedaction(redaction => redaction.SetFallbackRedactor<MaskingRedactor>());
        builder.Logging.EnableRedaction();

        return builder;
    }

    /// <summary>
    /// Adds Serilog request logging (method, path, status, elapsed, client IP) with
    /// the trace correlation properties from <see cref="PlatformLogEnricher"/>.
    /// Call after <c>UsePlatformSerilog</c> and before endpoint mapping.
    /// </summary>
    public static WebApplication UsePlatformRequestLogging(this WebApplication app)
    {
        app.UseSerilogRequestLogging(options =>
        {
            options.MessageTemplate =
                "HTTP {RequestMethod} {RequestPath} responded {StatusCode} in {Elapsed:0.000} ms";
            options.EnrichDiagnosticContext = (diagnosticContext, httpContext) =>
            {
                diagnosticContext.Set("ClientIp", httpContext.Connection.RemoteIpAddress?.ToString());
                diagnosticContext.Set("RequestHost", httpContext.Request.Host.Value);
            };
        });

        return app;
    }
}
