namespace Platform.Shared.Kernel.Primitives;

/// <summary>
/// Base exception for domain-level errors. Carries a typed error code and optional parameters for frontend localization.
/// Parameters use ICU MessageFormat keys (e.g. { "orderId": "guid" } → "Order {orderId} was cancelled").
/// Thrown from aggregate methods when a business rule is violated.
/// </summary>
public class DomainException : Exception
{
    public string ErrorCode { get; }
    public IReadOnlyDictionary<string, object>? Parameters { get; }

    public DomainException(string errorCode, string message, IReadOnlyDictionary<string, object>? parameters = null)
        : base(message)
    {
        ErrorCode = errorCode;
        Parameters = parameters;
    }

    public DomainException(string errorCode, string message, Exception innerException, IReadOnlyDictionary<string, object>? parameters = null)
        : base(message, innerException)
    {
        ErrorCode = errorCode;
        Parameters = parameters;
    }
}
