namespace Platform.Shared.Kernel.Primitives;

/// <summary>
/// A failure as its client is told it: <see cref="Code"/> and <see cref="Parameters"/> (the arguments of an ICU
/// MessageFormat message) are what the client renders in its own language, <see cref="Message"/> is English for a
/// developer and the log, <see cref="Kind"/> decides the HTTP status.
/// </summary>
public sealed record Error
{
    /// <summary>The code a client knows the failure by, <c>Area.Reason</c> (<c>Order.NotFound</c>).</summary>
    public string Code { get; }

    /// <summary>The failure in English, for a developer and the log; a client never shows it.</summary>
    public string Message { get; }

    /// <summary>The values the client's message names, by the names it uses; null for none.</summary>
    public IReadOnlyDictionary<string, object>? Parameters { get; }

    /// <summary>What the failure means to its caller — the HTTP status it is answered with.</summary>
    public DomainErrorKind Kind { get; }

    /// <summary>A failure; a <see cref="DomainErrorKind.Conflict"/> unless its kind is named.</summary>
    public Error(
        string code,
        string message,
        IReadOnlyDictionary<string, object>? parameters = null,
        DomainErrorKind kind = DomainErrorKind.Conflict)
    {
        Code = code;
        Message = message;
        Parameters = parameters;
        Kind = kind;
    }

    /// <summary><c>[Code] Message</c> — for a log line or a test's failure.</summary>
    public override string ToString() => $"[{Code}] {Message}";
}
