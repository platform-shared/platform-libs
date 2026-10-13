namespace Platform.Shared.Messaging;

/// <summary>
/// Typed constants for RabbitMQ message headers (TraceId, CorrelationId, etc.).
/// Never use magic strings for header keys.
/// </summary>
public static class MessageHeaders
{
    public const string TraceId = "trace-id";
    public const string CorrelationId = "correlation-id";
    public const string EventId = "event-id";
    public const string OccurredAtUtc = "occurred-at-utc";
}
