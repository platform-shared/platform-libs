using System.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Platform.Shared.Web;

/// <summary>
/// The problem details of every error answer — the exception handler's and a <see cref="ResultExtensions">result's</see>:
/// <c>errorCode</c>, <c>traceId</c>, and <c>params</c> and <c>errors</c> when there are any.
/// </summary>
internal static class PlatformProblem
{
    /// <summary>
    /// The W3C trace id of the current activity — the <c>TraceId</c> its log lines carry, so a client's
    /// <c>traceId</c> is found in the log; the connection's request id when no activity runs.
    /// </summary>
    public static string TraceId(HttpContext http)
        => Activity.Current?.TraceId.ToHexString() ?? http.TraceIdentifier;

    public static int StatusFor(DomainErrorKind kind) => kind switch
    {
        DomainErrorKind.NotFound => StatusCodes.Status404NotFound,
        DomainErrorKind.Forbidden => StatusCodes.Status403Forbidden,
        DomainErrorKind.Unauthorized => StatusCodes.Status401Unauthorized,
        DomainErrorKind.Validation => StatusCodes.Status422UnprocessableEntity,
        _ => StatusCodes.Status409Conflict
    };

    /// <summary>The <c>errorCode</c> of a request whose values a validator refused, its fields' entries in <c>errors</c>.</summary>
    public const string ValidationCode = "General.Validation";

    /// <summary>
    /// The platform <c>errorCode</c> for a bare HTTP status — used when the framework (authentication,
    /// authorization, routing, the rate limiter, request binding) produced the error rather than our code,
    /// so every error response still carries a code the client can branch on and localize.
    /// </summary>
    public static string CodeForStatus(int statusCode) => statusCode switch
    {
        StatusCodes.Status400BadRequest => "General.BadRequest",
        StatusCodes.Status401Unauthorized => "General.Unauthorized",
        StatusCodes.Status403Forbidden => "General.Forbidden",
        StatusCodes.Status404NotFound => "General.NotFound",
        StatusCodes.Status405MethodNotAllowed => "General.MethodNotAllowed",
        StatusCodes.Status409Conflict => "General.Conflict",
        StatusCodes.Status413PayloadTooLarge => "General.PayloadTooLarge",
        StatusCodes.Status415UnsupportedMediaType => "General.UnsupportedMediaType",
        StatusCodes.Status429TooManyRequests => "General.TooManyRequests",
        StatusCodes.Status502BadGateway => "General.UpstreamFailure",
        StatusCodes.Status503ServiceUnavailable => "General.ServiceUnavailable",
        >= 500 => "General.Internal",
        _ => "General.Error"
    };

    /// <summary>Attaches the <c>errors</c> list (the single <see cref="ProblemError"/> shape) when there is one.</summary>
    public static void AddErrors(ProblemDetails problem, IReadOnlyList<ProblemError>? errors)
    {
        if (errors is { Count: > 0 })
        {
            problem.Extensions["errors"] = errors;
        }
    }

    /// <summary>Builds the common ProblemDetails envelope (type/title/status + errorCode/traceId/params).</summary>
    public static ProblemDetails Create(
        int statusCode,
        string title,
        string errorCode,
        IReadOnlyDictionary<string, object>? parameters,
        HttpContext http)
    {
        var problem = new ProblemDetails
        {
            Type = $"https://developer.platform.com/errors/{errorCode.ToLowerInvariant().Replace('.', '/')}",
            Title = title,
            Status = statusCode,
            Extensions = new Dictionary<string, object?>
            {
                ["errorCode"] = errorCode,
                ["traceId"] = TraceId(http)
            }
        };

        if (parameters is not null)
        {
            problem.Extensions["params"] = parameters;
        }

        return problem;
    }
}
