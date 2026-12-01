using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Platform.Shared.Web;

/// <summary>
/// An endpoint's answer from a <see cref="Result"/>: its success as a typed result, its failure as the platform's problem
/// (<c>errorCode</c> + <c>traceId</c> + <c>params</c>, the status the error's <see cref="DomainErrorKind"/> implies) — the
/// same envelope <see cref="GlobalExceptionHandler"/> writes, so a client sees one shape on every path. The types are the
/// endpoint's: its API document names the success's body, and the route declares the problems it may answer
/// (<c>ProducesProblem</c>).
/// </summary>
public static class ResultExtensions
{
    /// <summary>A success is 204 — nothing to say; a failure, its problem.</summary>
    public static Results<NoContent, ProblemHttpResult> ToResponse(this Result result, HttpContext http)
        => result.IsSuccess ? TypedResults.NoContent() : Problem(result.Errors, http);

    /// <summary>A success is 200 with the value; a failure, its problem.</summary>
    public static Results<Ok<T>, ProblemHttpResult> ToResponse<T>(this Result<T> result, HttpContext http)
        => result.IsSuccess ? TypedResults.Ok(result.Value) : Problem(result.Errors, http);

    private static ProblemHttpResult Problem(IReadOnlyList<Error> errors, HttpContext http)
    {
        var primary = errors[0];
        var status = PlatformProblem.StatusFor(primary.Kind);
        var problem = PlatformProblem.Create(status, primary.Message, primary.Code, primary.Parameters, http);

        // More than one error (e.g. a batch): keep the primary as the headline and list all of them in the
        // same ProblemError shape the validation path uses (no field — domain errors are not per-field).
        if (errors.Count > 1)
        {
            PlatformProblem.AddErrors(problem, errors
                .Select(e => new ProblemError(
                    null,
                    e.Code,
                    e.Message,
                    e.Parameters?.ToDictionary(p => p.Key, p => (object?)p.Value)))
                .ToList());
        }

        return TypedResults.Problem(problem);
    }
}
