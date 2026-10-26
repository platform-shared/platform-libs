namespace Platform.Shared.Kernel.Primitives;

/// <summary>
/// Base exception for domain-level errors. Carries a typed error code, optional parameters for frontend
/// localization, and a <see cref="DomainErrorKind"/> that the web layer maps to an HTTP status.
/// Parameters use ICU MessageFormat keys (e.g. { "orderId": "guid" } → "Order {orderId} was cancelled").
/// The message is an English developer/log fallback; the UI renders <see cref="ErrorCode"/> +
/// <see cref="Parameters"/> through its own dictionary, so the backend stays language-agnostic.
/// Thrown from aggregate methods when a business rule is violated.
/// </summary>
public class DomainException : Exception
{
    public string ErrorCode { get; }
    public IReadOnlyDictionary<string, object>? Parameters { get; }
    public DomainErrorKind Kind { get; }

    public DomainException(
        string errorCode,
        string message,
        IReadOnlyDictionary<string, object>? parameters = null,
        DomainErrorKind kind = DomainErrorKind.Conflict)
        : base(message)
    {
        ErrorCode = errorCode;
        Parameters = parameters;
        Kind = kind;
    }

    public DomainException(
        string errorCode,
        string message,
        Exception innerException,
        IReadOnlyDictionary<string, object>? parameters = null,
        DomainErrorKind kind = DomainErrorKind.Conflict)
        : base(message, innerException)
    {
        ErrorCode = errorCode;
        Parameters = parameters;
        Kind = kind;
    }
}
