namespace Platform.Shared.Kernel;

/// <summary>
/// Base exception for domain-level errors. Carries a typed error code.
/// Thrown from aggregate methods when a business rule is violated.
/// </summary>
public class DomainException : Exception
{
    public string ErrorCode { get; }

    public DomainException(string errorCode, string message)
        : base(message)
    {
        ErrorCode = errorCode;
    }

    public DomainException(string errorCode, string message, Exception innerException)
        : base(message, innerException)
    {
        ErrorCode = errorCode;
    }
}