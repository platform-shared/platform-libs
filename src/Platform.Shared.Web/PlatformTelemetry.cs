using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using OpenTelemetry;
using OpenTelemetry.Exporter;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace Platform.Shared.Web;

/// <summary>
/// A web process's spans and metrics, registered by <see cref="WebServiceCollectionExtensions.AddPlatformWeb"/>; each
/// platform registration adds the spans and meters of what it wires (the database, the bus, the scheduler). A request is
/// a trace — a probe is none —, its outgoing HTTP calls spans of it; the meters are the runtime's (processor time,
/// memory, the collector, the thread pool), the requests', Kestrel's connections' and the outgoing calls'. They are
/// shipped where <see cref="TelemetryOptions.Endpoint"/> names a receiver, the metrics as deltas once a minute.
/// </summary>
internal static class PlatformTelemetry
{
    private const string TracesPath = "/v1/traces";
    private const string MetricsPath = "/v1/metrics";

    private static readonly string[] Meters =
        ["System.Runtime", "Microsoft.AspNetCore.Hosting", "Microsoft.AspNetCore.Server.Kestrel", "System.Net.Http"];

    public static void Register(IServiceCollection services)
    {
        services.AddOptions<TelemetryOptions>()
            .BindConfiguration(TelemetryOptions.SectionName)
            .Validate(
                options => options.Endpoint is null || LoggingExtensions.IsHttpAddress(options.Endpoint),
                $"{TelemetryOptions.EndpointKey} must be the absolute http or https address of the OpenTelemetry receiver the spans and metrics are shipped to.")
            .ValidateOnStart();

        services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddDetector(
                provider => new ApplicationResource(provider.GetRequiredService<IHostEnvironment>())))
            .WithTracing(tracing => tracing
                .SetSampler(new ParentBasedSampler(new WorkSampler()))
                .AddAspNetCoreInstrumentation(options => options.Filter = http => !ProbeEndpoint.IsProbe(http.Request.Path))
                .AddHttpClientInstrumentation())
            .WithMetrics(metrics => metrics.AddMeter(Meters));

        // Deferred to the providers' build, where the section is read: without a receiver no exporter exists at all.
        services.ConfigureOpenTelemetryTracerProvider((provider, tracing) =>
        {
            if (Receiver(provider, TracesPath) is { } receiver)
            {
                tracing.AddProcessor(new BatchActivityExportProcessor(new OtlpTraceExporter(receiver)));
            }
        });
        services.ConfigureOpenTelemetryMeterProvider((provider, metrics) =>
        {
            if (Receiver(provider, MetricsPath) is { } receiver)
            {
                // Deltas: a receiver that keeps metrics as they come (Seq does) charts a cumulative sum as an ever-rising line.
                metrics.AddReader(new PeriodicExportingMetricReader(new OtlpMetricExporter(receiver))
                {
                    TemporalityPreference = MetricReaderTemporalityPreference.Delta
                });
            }
        });
    }

    private static OtlpExporterOptions? Receiver(IServiceProvider provider, string signalPath)
    {
        var endpoint = provider.GetRequiredService<IOptions<TelemetryOptions>>().Value.Endpoint;
        return endpoint is null
            ? null
            : new OtlpExporterOptions
            {
                Endpoint = new Uri(endpoint.TrimEnd('/') + signalPath),
                Protocol = OtlpExportProtocol.HttpProtobuf,
                // The options read OTel's own variables first; a header a host put there (Aspire's key of its dashboard)
                // is no business of this receiver's.
                Headers = null
            };
    }

    /// <summary>
    /// A trace begins at a piece of work — a request, a consumed message, a job's run —, never at a call made outside one:
    /// a client's span with no parent is a background poll (the outbox's delivery, the scheduler's check-in, a log sink's
    /// batch), and a trace of each would bury the work's. Under a parent, the parent decides (<see cref="ParentBasedSampler"/>):
    /// a probe's request is no trace, nor are the calls it makes.
    /// </summary>
    private sealed class WorkSampler : Sampler
    {
        public override SamplingResult ShouldSample(in SamplingParameters samplingParameters)
            => new(samplingParameters.Kind == ActivityKind.Client ? SamplingDecision.Drop : SamplingDecision.RecordAndSample);
    }

    /// <summary>The process named as its logs name it (<c>Application</c>): the service's name of its spans and metrics.</summary>
    private sealed class ApplicationResource(IHostEnvironment environment) : IResourceDetector
    {
        public Resource Detect() => ResourceBuilder.CreateEmpty().AddService(environment.ApplicationName).Build();
    }
}
