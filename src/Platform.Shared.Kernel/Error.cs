namespace Platform.Shared.Kernel;

/// <summary>
/// Represents a typed error with a code, message, and optional metadata.
/// Used with Result/Result&lt;T&gt; for domain and application errors.
/// </summary>
public sealed record Error
{
    public string Code { get; }
    public string Message { get; }
    public IReadOnlyDictionary<string, object>? Metadata { get; }

    public Error(string code, string message, IReadOnlyDictionary<string, object>? metadata = null)
    {
        Code = code;
        Message = message;
        Metadata = metadata;
    }

    public override string ToString() => $"[{Code}] {Message}";
}