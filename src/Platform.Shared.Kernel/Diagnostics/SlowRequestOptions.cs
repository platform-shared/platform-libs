namespace Platform.Shared.Kernel.Diagnostics;

/// <summary>
/// The <c>SlowRequests</c> section: how long a request may take before its log line becomes a Warning — a command or a
/// query in the MediatR pipeline and an HTTP request in the request log alike.
/// </summary>
public sealed class SlowRequestOptions
{
    /// <summary>The configuration section: <c>SlowRequests</c>.</summary>
    public const string SectionName = "SlowRequests";

    /// <summary>A request that takes longer is logged as a Warning. Half a second unless configured; it must be positive.</summary>
    public TimeSpan Threshold { get; set; } = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// Whether the settings hold: a positive <see cref="Threshold"/>. Every registration of the section checks it at start,
    /// stopping with <see cref="ThresholdNotPositive"/> otherwise.
    /// </summary>
    public bool IsValid => Threshold > TimeSpan.Zero;

    /// <summary>The failure a start stops with when <see cref="IsValid"/> does not hold — it names the key.</summary>
    public const string ThresholdNotPositive = "SlowRequests:Threshold must be positive.";
}
