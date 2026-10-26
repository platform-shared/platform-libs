using System.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Platform.Shared.Kernel.Primitives;

namespace Platform.Shared.Web;

/// <summary>
/// Single place that builds RFC 7807 ProblemDetails for every error path — the centralized
/// <see cref="GlobalExceptionHandler"/> and the <see cref="ResultExtensions">Result→HTTP mapper</see> —
/// so the client always sees one error shape: <c>errorCode</c> + <c>traceId</c> + optional
/// <c>params</c>/<c>errors</c>.
/// </summary>
internal static class PlatformProblem
{
    /// <summary>
    /// The W3C trace id of the current <see cref="Activity"/> — the SAME value
    /// <see cref="PlatformLogEnricher"/> writes to logs as <c>TraceId</c> — so a traceId returned to
    /// the client can be found directly in Seq. Falls back to the connection-level request id when no
    /// activity is running (e.g. outside a traced request).
    /// </summary>
    public static string TraceId(HttpContext http)
        => Activity.Current?.TraceId.ToHexString() ?? http.TraceIdentifier;

    /// <summary>Maps a domain error kind to its HTTP status code.</summary>
    public static int StatusFor(DomainErrorKind kind) => kind switch
    {
        DomainErrorKind.NotFound => StatusCodes.Status404NotFound,
        DomainErrorKind.Forbidden => StatusCodes.Status403Forbidden,
        DomainErrorKind.Unauthorized => StatusCodes.Status401Unauthorized,
        DomainErrorKind.Validation => StatusCodes.Status422UnprocessableEntity,
        _ => StatusCodes.Status409Conflict
    };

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
