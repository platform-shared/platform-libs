namespace Platform.Shared.Contracts;

/// <summary>
/// Base record for all integration events published to RabbitMQ.
/// Every event carries a mandatory envelope for idempotency, tracing, and correlation.
/// </summary>
public abstract record IntegrationEvent
{
    /// <summary>Unique event identifier. Consumers use this for idempotency (deduplication).</summary>
    public Guid EventId { get; init; }

    /// <summary>UTC timestamp when the domain event occurred.</summary>
    public DateTime OccurredAtUtc { get; init; }

    /// <summary>W3C Trace Context identifier for distributed tracing.</summary>
    public string TraceId { get; init; } = string.Empty;

    /// <summary>Correlation identifier, typically the source aggregate ID.</summary>
    public Guid CorrelationId { get; init; }
}
