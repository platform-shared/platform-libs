using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Platform.Shared.Kernel.Diagnostics;

namespace Platform.Shared.Web;

/// <summary>
/// Registration helpers: AddPlatformWeb registers the error pipeline (IExceptionHandler, ProblemDetails,
/// binding failures as exceptions). UsePlatformWeb adds its middleware and maps the health checks.
/// </summary>
public static class WebServiceCollectionExtensions
{
    // Kestrel's own configuration of its limits, as its documentation names it.
    private const string KestrelLimitsSection = "Kestrel:Limits";

    /// <summary>
    /// Registers standard platform web services: ProblemDetails, the ExceptionHandler and the health check
    /// service behind <c>/ready</c> (the platform registrations — database, Redis, bus — add their checks).
    /// </summary>
    public static IServiceCollection AddPlatformWeb(this IServiceCollection services)
    {
        services.AddHttpContextAccessor();

        // How long a request may take before the request log writes it as a Warning (UsePlatformRequestLogging).
        services.AddOptions<SlowRequestOptions>()
            .BindConfiguration(SlowRequestOptions.SectionName)
            .Validate(options => options.Threshold > TimeSpan.Zero, "SlowRequests:Threshold must be positive.")
            .ValidateOnStart();

        // What the process shows of itself to a developer: the deployment's to turn on, off without it.
        services.AddOptions<DiagnosticsOptions>()
            .BindConfiguration(DiagnosticsOptions.SectionName)
            .ValidateOnStart();

        services.AddPlatformProblemDetails();
        services.AddSingleton<IExceptionHandler, GlobalExceptionHandler>();
        services.AddPlatformHealthChecks();

        // Minimal APIs throw BadHttpRequestException for a request they cannot bind in EVERY environment.
        // The framework default does so only in Development and otherwise answers an empty 400, so a
        // malformed body would never reach GlobalExceptionHandler and its problem shape.
        services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = true);

        // Kestrel's own default is about 28.6 MB a body - far beyond any command of the platform; a route that takes
        // more declares it (RequestLimits). The platform's value is a default: Kestrel's own section, bound after it,
        // keeps whatever limit a deployment sets there for every route.
        services.AddOptions<KestrelServerOptions>().Configure<IConfiguration>((options, configuration) =>
        {
            options.Limits.MaxRequestBodySize = RequestLimits.DefaultBodyBytes;
            configuration.GetSection(KestrelLimitsSection).Bind(options.Limits);
        });

        // The client's address and scheme behind the edge proxy (X-Forwarded-For / -Proto), taken only from the
        // proxies the configuration names (TrustedProxiesOptions). None named — the headers are ignored: a client
        // could otherwise claim any address (and dodge every limit per address) or scheme.
        services.AddOptions<TrustedProxiesOptions>()
            .BindConfiguration(TrustedProxiesOptions.SectionName)
            .Validate(
                o => o.KnownProxies.All(proxy => IPAddress.TryParse(proxy, out _)),
                $"Every {TrustedProxiesOptions.SectionName}:{nameof(TrustedProxiesOptions.KnownProxies)} entry must be an IP address.")
            .Validate(
                o => o.KnownNetworks.All(network => System.Net.IPNetwork.TryParse(network, out _)),
                $"Every {TrustedProxiesOptions.SectionName}:{nameof(TrustedProxiesOptions.KnownNetworks)} entry must be a network in CIDR form.")
            .ValidateOnStart();

        services.AddOptions<ForwardedHeadersOptions>().Configure<IOptions<TrustedProxiesOptions>>((options, settings) =>
        {
            // Only the configured proxies: the framework's default (loopback) goes.
            options.KnownProxies.Clear();
            options.KnownIPNetworks.Clear();
            foreach (var proxy in settings.Value.KnownProxies)
            {
                options.KnownProxies.Add(IPAddress.Parse(proxy));
            }

            foreach (var network in settings.Value.KnownNetworks)
            {
                options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network));
            }

            // Empty lists do NOT mean "trust nobody": the middleware then takes the headers from ANY caller. With no
            // proxy configured the headers are switched off instead.
            options.ForwardedHeaders = options.KnownProxies.Count + options.KnownIPNetworks.Count > 0
                ? ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto
                : ForwardedHeaders.None;
        });
        return services;
    }

    /// <summary>The configuration section naming the trusted proxies (<see cref="TrustedProxiesOptions"/>).</summary>
    public const string ForwardedHeadersSection = TrustedProxiesOptions.SectionName;

    /// <summary>
    /// Adds the platform error middleware and maps the probes (<c>/health</c>, <c>/ready</c>). Call it FIRST after
    /// <c>Build()</c> — right after <c>UsePlatformRequestLogging</c>, so the request log records the final
    /// status — and before authentication, the rate limiter and the proxy: the error middleware only
    /// covers what runs after it, so anything earlier would fail as an empty 500 and answer a bare
    /// 401/403/429 without a body.
    /// </summary>
    public static WebApplication UsePlatformWeb(this WebApplication app)
    {
        // First: everything after it — the limits per address, the logs, the URLs a service builds — sees the
        // client behind the trusted proxy.
        app.UseForwardedHeaders();
        app.UseExceptionHandler();

        // Any error status written without a body (an authentication challenge or forbid, an unknown route,
        // a wrong method, the rate limiter, Results.StatusCode) becomes a ProblemDetails with errorCode +
        // traceId through the ProblemDetails service.
        app.UseStatusCodePages();
        app.MapPlatformHealthChecks();
        return app;
    }
}
