namespace Platform.Shared.Web;

/// <summary>
/// Where a process ships its spans and metrics — the <c>Telemetry</c> section, part of a deployment's environment: an
/// OpenTelemetry receiver over OTLP/HTTP (protobuf). Without it the process keeps its traces — a trace id in its logs,
/// its answers and its messages — and ships nothing.
/// </summary>
public sealed class TelemetryOptions
{
    /// <summary>The configuration section: <c>Telemetry</c>.</summary>
    public const string SectionName = "Telemetry";

    /// <summary>The key of <see cref="Endpoint"/>: <c>Telemetry:Endpoint</c>.</summary>
    public const string EndpointKey = SectionName + ":" + nameof(Endpoint);

    /// <summary>
    /// The receiver's base address, absolute http or https; each signal's path is appended to it, as OTLP does to a base
    /// endpoint — <c>/v1/traces</c>, <c>/v1/metrics</c> (Seq's base is <c>…/ingest/otlp</c>). None: nothing is shipped.
    /// </summary>
    public string? Endpoint { get; init; }
}
