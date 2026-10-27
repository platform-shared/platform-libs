namespace Platform.Shared.Web;

/// <summary>
/// One entry of a ProblemDetails <c>errors</c> list — the single shape every error path uses (request
/// validation, an unreadable request body, a multi-error <c>Result</c>), so a client parses one structure:
/// <list type="bullet">
/// <item><see cref="Field"/> — the camelCase path of the offending request field as the client sent it
/// (<c>shippingAddress</c>, <c>lines[0].quantity</c>); <c>null</c> when the error is not about one field.</item>
/// <item><see cref="Code"/> — a stable, machine-readable code the frontend localizes
/// (<c>Validation.NotNull</c>, <c>Order.ShippingAddressRequired</c>, …).</item>
/// <item><see cref="Message"/> — an English developer fallback, never shown as-is to a user.</item>
/// <item><see cref="Params"/> — flat values for the localized message (<c>comparisonValue</c>,
/// <c>maxLength</c>, …); <c>null</c> when there are none.</item>
/// </list>
/// </summary>
public sealed record ProblemError(
    string? Field,
    string Code,
    string Message,
    IReadOnlyDictionary<string, object?>? Params = null);
