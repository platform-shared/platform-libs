namespace Platform.Shared.Kernel.Primitives;

/// <summary>A business rule refused, thrown; its parts mean what an <see cref="Error"/>'s do.</summary>
public class DomainException : Exception
{
    /// <inheritdoc cref="Error.Code"/>
    public string ErrorCode { get; }

    /// <inheritdoc cref="Error.Parameters"/>
    public IReadOnlyDictionary<string, object>? Parameters { get; }

    /// <inheritdoc cref="Error.Kind"/>
    public DomainErrorKind Kind { get; }

    /// <summary>A refusal by its code, its English message and the parameters the client's message takes.</summary>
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

    /// <summary>A refusal caused by another exception, which the log keeps beside it.</summary>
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
