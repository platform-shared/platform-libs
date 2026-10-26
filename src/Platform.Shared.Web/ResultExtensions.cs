using Microsoft.AspNetCore.Http;
using Platform.Shared.Kernel.Primitives;

namespace Platform.Shared.Web;

/// <summary>
/// Maps a <see cref="Result"/> to an <see cref="IResult"/>. A failure becomes an RFC 7807
/// ProblemDetails (<c>errorCode</c> + <c>traceId</c> + <c>params</c>) with the HTTP status implied by the
/// error's <see cref="DomainErrorKind"/> — the SAME envelope <see cref="GlobalExceptionHandler"/>
/// produces — so endpoints never hand-roll error responses and the client sees one shape on every path.
/// </summary>
public static class ResultExtensions
{
    /// <summary>Returns 200 (no body) on success, otherwise a ProblemDetails for the failure.</summary>
    public static IResult ToProblem(this Result result, HttpContext http)
        => result.IsSuccess ? Results.Ok() : Problem(result.Errors, http);

    /// <summary>Returns 200 with the value on success, otherwise a ProblemDetails for the failure.</summary>
    public static IResult ToProblem<T>(this Result<T> result, HttpContext http)
        => result.IsSuccess ? Results.Ok(result.Value) : Problem(result.Errors, http);

    private static IResult Problem(IReadOnlyList<Error> errors, HttpContext http)
    {
        var primary = errors[0];
        var status = PlatformProblem.StatusFor(primary.Kind);
        var problem = PlatformProblem.Create(status, primary.Message, primary.Code, primary.Parameters, http);

        // More than one error (e.g. a batch): keep the primary as the headline and list the rest.
        if (errors.Count > 1)
        {
            problem.Extensions["errors"] = errors
                .Select(e => new { code = e.Code, message = e.Message, @params = e.Parameters })
                .ToArray();
        }

        return Results.Problem(problem);
    }
}
