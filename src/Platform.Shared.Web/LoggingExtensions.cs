using System.Reflection;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Serilog;
using Serilog.Events;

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
    /// Registers Serilog on the host, reading configuration and services.
    /// </summary>
    public static WebApplicationBuilder UsePlatformSerilog(this WebApplicationBuilder builder)
    {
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
