using Microsoft.AspNetCore.Builder;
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
        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Information()
            .MinimumLevel.Override("Microsoft.AspNetCore", LogEventLevel.Warning)
            .Enrich.FromLogContext()
            .WriteTo.Console(outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] {Message:lj}{NewLine}{Exception}")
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
            .Enrich.FromLogContext());

        return builder;
    }
}