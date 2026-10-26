namespace Platform.Shared.Kernel.Primitives;

/// <summary>
/// Represents a typed error with a code, developer message, parameters for frontend localization, and a
/// <see cref="DomainErrorKind"/> that lets the web layer pick the right HTTP status.
/// Parameters use ICU MessageFormat keys (e.g. { "orderId": "guid" } → "Order {orderId} was cancelled").
/// The <see cref="Message"/> is an English developer/log fallback; the UI renders <see cref="Code"/> +
/// <see cref="Parameters"/> through its own dictionary, so the backend stays language-agnostic.
/// </summary>
public sealed record Error
{
    public string Code { get; }
    public string Message { get; }
    public IReadOnlyDictionary<string, object>? Parameters { get; }
    public DomainErrorKind Kind { get; }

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

    public override string ToString() => $"[{Code}] {Message}";
}
