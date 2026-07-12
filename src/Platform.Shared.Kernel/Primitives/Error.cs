namespace Platform.Shared.Kernel.Primitives;

/// <summary>
/// Represents a typed error with a code, developer message, and parameters for frontend localization.
/// Parameters use ICU MessageFormat keys (e.g. { "orderId": "guid" } → "Order {orderId} was cancelled").
/// </summary>
public sealed record Error
{
    public string Code { get; }
    public string Message { get; }
    public IReadOnlyDictionary<string, object>? Parameters { get; }

    public Error(string code, string message, IReadOnlyDictionary<string, object>? parameters = null)
    {
        Code = code;
        Message = message;
        Parameters = parameters;
    }

    public override string ToString() => $"[{Code}] {Message}";
}
