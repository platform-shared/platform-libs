namespace Platform.Shared.Web;

/// <summary>
/// What a process shows of itself to a developer — the <c>Diagnostics</c> section, part of a deployment's environment: on
/// where a developer works (the local stack, a test host), off unless a deployment turns it on.
/// </summary>
public sealed class DiagnosticsOptions
{
    /// <summary>The configuration section: <c>Diagnostics</c>.</summary>
    public const string SectionName = "Diagnostics";

    /// <summary>The process publishes its API document (<c>/openapi/v1.json</c>) and the page that reads it, anonymous.</summary>
    public bool ApiDocument { get; init; }

    /// <summary>An error answer of an exception carries its stack (<c>stackTrace</c>) — <see cref="GlobalExceptionHandler"/>.</summary>
    public bool StackTraces { get; init; }
}
