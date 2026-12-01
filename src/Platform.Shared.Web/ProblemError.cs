namespace Platform.Shared.Web;

/// <summary>
/// One entry of a problem's <c>errors</c> — the one shape every error path uses (a request's validation, a body that
/// cannot be read, several errors of a <c>Result</c>), so a client reads one structure.
/// </summary>
/// <param name="Field">
/// The camelCase path of the request's field as the client sent it (<c>shippingAddress</c>, <c>lines[0].quantity</c>); null
/// when the error is not about one field.
/// </param>
/// <param name="Code">The stable code a client localizes (<c>Validation.NotNull</c>, <c>Order.ShippingAddressRequired</c>).</param>
/// <param name="Message">An English fallback for a developer — never shown to a user as it is.</param>
/// <param name="Params">The values of the code's message, flat (<c>maxLength</c>); null when it has none.</param>
public sealed record ProblemError(
    string? Field,
    string Code,
    string Message,
    IReadOnlyDictionary<string, object?>? Params = null);
