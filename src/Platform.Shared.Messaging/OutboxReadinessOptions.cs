namespace Platform.Shared.Messaging;

/// <summary>
/// The publisher's outbox readiness check, bound from <c>Messaging:Outbox</c>: once the oldest undelivered event
/// has waited longer than <see cref="MaxAge"/>, <c>/ready</c> reports the outbox <c>Degraded</c>.
/// </summary>
public sealed class OutboxReadinessOptions
{
    /// <summary>The configuration section: <c>Messaging:Outbox</c>.</summary>
    public const string SectionName = "Messaging:Outbox";

    /// <summary>The name of the outbox readiness check in <c>/ready</c>.</summary>
    public const string CheckName = "outbox";

    /// <summary>
    /// How long an event may wait in the outbox before it counts as stuck. With the broker up an event leaves
    /// within seconds; a minute leaves room for a burst.
    /// </summary>
    public TimeSpan MaxAge { get; set; } = TimeSpan.FromMinutes(1);
}
