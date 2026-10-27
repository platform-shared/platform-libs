using MassTransit.Logging;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry.Trace;

namespace Platform.Shared.Messaging;

/// <summary>
/// Keeps one trace across the broker. MassTransit starts its send and consume activities — and carries the
/// W3C trace context in the message headers — only when something listens to its activity source; without
/// a listener a consumer runs with no activity, its logs lose the TraceId and the events it publishes carry
/// an empty one. Registering the source with OpenTelemetry makes the trace of the publishing request continue
/// in the consumer. Nothing is exported yet: shipping traces (e.g. OTLP to Seq) is a separate decision.
/// </summary>
internal static class BusTracing
{
    // Always sample: the parent is usually a request activity nobody recorded (ASP.NET starts one for its
    // logs, unsampled), and a parent-based sampler would then skip the send activity and with it the
    // trace context in the headers.
    public static void Register(IServiceCollection services)
        => services.AddOpenTelemetry().WithTracing(tracing => tracing
            .SetSampler(new AlwaysOnSampler())
            .AddSource(DiagnosticHeaders.DefaultListenerName));
}
