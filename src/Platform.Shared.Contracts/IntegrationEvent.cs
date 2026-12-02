namespace Platform.Shared.Contracts;

/// <summary>
/// An event a service publishes to the others through the bus. Its envelope — the four properties here — is filled by
/// the platform as the event leaves the save that raised it; a service sets none of it.
/// </summary>
public abstract record IntegrationEvent
{
    /// <summary>The event's own id (a UUIDv7); a consumer that sees it again knows a redelivery.</summary>
    public Guid EventId { get; init; }

    /// <summary>When the change that raised it was saved (UTC).</summary>
    public DateTime OccurredAtUtc { get; init; }

    /// <summary>The trace the change ran in — 32 lowercase hex digits, the W3C trace id; empty when it ran in none.</summary>
    public string TraceId { get; init; } = string.Empty;

    /// <summary>The id of the aggregate that raised it.</summary>
    public Guid CorrelationId { get; init; }
}
