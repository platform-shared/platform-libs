namespace Platform.Shared.Messaging;

/// <summary>
/// The retry policy every consumer receive endpoint gets, bound from <c>Messaging:Retry</c> — never hardcoded.
/// When a consumer throws, the message is retried after each of the <see cref="Intervals"/> in turn; once they
/// are used up MassTransit publishes a <c>Fault</c> and moves the message to the endpoint's <c>_error</c> queue.
/// A <see cref="DomainException"/> is a business rejection, not a transient failure, and is never retried.
/// The retries run in memory while the message is held, so the ladder is meant for short blips of a
/// dependency (seconds); a longer outage ends in <c>_error</c>, from where an operator redelivers it.
/// </summary>
public sealed class ConsumerRetryOptions
{
    /// <summary>The configuration section: <c>Messaging:Retry</c>.</summary>
    public const string SectionName = "Messaging:Retry";

    /// <summary>The longest single delay accepted: a pending retry holds the message and a consumer slot.</summary>
    public static readonly TimeSpan MaxInterval = TimeSpan.FromMinutes(1);

    /// <summary>The ladder used when a service configures none.</summary>
    public static readonly IReadOnlyList<TimeSpan> DefaultIntervals =
        [TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(15)];

    /// <summary><c>false</c> turns retries off: a failing message goes straight to <c>_error</c>.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>The delay before each retry; the number of entries is the number of retries.</summary>
    public TimeSpan[]? Intervals { get; set; }

    /// <summary>The configured ladder, or <see cref="DefaultIntervals"/> when none is configured.</summary>
    public IReadOnlyList<TimeSpan> EffectiveIntervals => Intervals is { Length: > 0 } ? Intervals : DefaultIntervals;
}
