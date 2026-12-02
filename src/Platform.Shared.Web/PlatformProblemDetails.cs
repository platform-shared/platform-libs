namespace Platform.Shared.Web;

/// <summary>
/// The body of every error answer of a platform process, as its API document describes it: problem details (RFC 9457,
/// <c>application/problem+json</c>) with the platform's members. A problem may carry extensions of its own beside them (an
/// unready probe its checks).
/// </summary>
/// <param name="Type">A URI naming the kind of problem.</param>
/// <param name="Title">An English summary for a developer — never shown to a user as it is.</param>
/// <param name="Status">The answer's HTTP status, as the response carries it.</param>
/// <param name="ErrorCode">The stable code a client branches on and localizes (<c>General.NotFound</c>, <c>Order.AlreadyShipped</c>).</param>
/// <param name="TraceId">The W3C trace id of the request — the one its log lines carry.</param>
/// <param name="Params">The values of the code's message, flat; absent when it has none.</param>
/// <param name="Errors">One entry per problem — of a request's fields, or of several at once; absent when there is one.</param>
public sealed record PlatformProblemDetails(
    string Type,
    string Title,
    int Status,
    string ErrorCode,
    string TraceId,
    IReadOnlyDictionary<string, object?>? Params = null,
    IReadOnlyList<ProblemError>? Errors = null);
