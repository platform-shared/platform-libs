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
/// A platform process's web half: <see cref="AddPlatformWeb"/> registers it, <see cref="UsePlatformWeb"/> puts it in
/// the pipeline.
/// </summary>
public static class WebServiceCollectionExtensions
{
    private const string KestrelLimitsSection = "Kestrel:Limits";

    /// <summary>
    /// The platform's web services: the error answers (<see cref="GlobalExceptionHandler"/>, problem details, a request
    /// that cannot be bound thrown in every environment), the probes behind <c>/ready</c> (each platform registration adds
    /// its check), a request body of at most <see cref="RequestLimits.DefaultBodyBytes"/> unless a route declares more or
    /// <c>Kestrel:Limits</c> says otherwise, the client's address taken from the trusted proxies alone
    /// (<see cref="TrustedProxiesOptions"/>), and the <c>SlowRequests</c> and <c>Diagnostics</c> sections.
    /// </summary>
    public static IServiceCollection AddPlatformWeb(this IServiceCollection services)
    {
        services.AddHttpContextAccessor();

        services.AddOptions<SlowRequestOptions>()
            .BindConfiguration(SlowRequestOptions.SectionName)
            .Validate(options => options.Threshold > TimeSpan.Zero, "SlowRequests:Threshold must be positive.")
            .ValidateOnStart();

        services.AddOptions<DiagnosticsOptions>()
            .BindConfiguration(DiagnosticsOptions.SectionName)
            .ValidateOnStart();

        services.AddPlatformProblemDetails();
        services.AddSingleton<IExceptionHandler, GlobalExceptionHandler>();
        services.AddPlatformHealthChecks();

        // Minimal APIs throw BadHttpRequestException for a request they cannot bind in every environment: the
        // framework's default does so only in Development and otherwise answers an empty 400, so a malformed body
        // would never reach GlobalExceptionHandler and its problem shape.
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

            // Empty lists do not mean "trust nobody": the middleware then takes the headers from any caller. With no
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
    /// The forwarded headers, the error answers and the probes (<c>/health</c>, <c>/ready</c>). Called first after
    /// <c>Build()</c> — right after <c>UsePlatformRequestLogging</c>, so the request log records the final status — and
    /// before authentication, the limiter and the proxy: the error answers cover only what runs after them, and anything
    /// earlier would fail as an empty 500 or answer a bare 401, 403 or 429.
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
