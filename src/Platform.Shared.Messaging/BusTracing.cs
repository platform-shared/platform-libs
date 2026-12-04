using MassTransit.Logging;
using MassTransit.Monitoring;
using Microsoft.Extensions.DependencyInjection;

namespace Platform.Shared.Messaging;

/// <summary>
/// Keeps one trace across the broker and counts the bus's work. MassTransit starts its send and consume activities — and
/// carries the W3C trace context in the message headers — only when something listens to its activity source; without
/// a listener a consumer runs with no activity, its logs lose the TraceId and the events it publishes carry an empty one.
/// Registering the source with OpenTelemetry makes the trace of the publishing work — a request, a consumed message, a
/// job's run, each recorded by the platform's tracing — continue in the consumer. Its meter gives the messages sent and
/// consumed, their faults and durations.
/// </summary>
internal static class BusTracing
{
    public static void Register(IServiceCollection services)
        => services.AddOpenTelemetry()
            .WithTracing(tracing => tracing.AddSource(DiagnosticHeaders.DefaultListenerName))
            .WithMetrics(metrics => metrics.AddMeter(InstrumentationOptions.MeterName));
}
