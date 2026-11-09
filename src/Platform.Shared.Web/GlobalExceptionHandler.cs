using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Net.Mime;
using System.Text.Json;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Platform.Shared.Kernel.Primitives;

namespace Platform.Shared.Web;

/// <summary>
/// Centralized exception handler. Maps known exceptions to RFC 7807 ProblemDetails responses.
/// No try/catch in endpoints — all errors flow through this single handler.
/// Stack traces are only included in Development environment.
/// </summary>
public sealed class GlobalExceptionHandler(
    IHostEnvironment env,
    ILogger<GlobalExceptionHandler> logger,
    IEnumerable<ITransientFailureClassifier> transientFailureClassifiers) : IExceptionHandler
{
    /// <summary>When a client should retry a request that failed on a temporarily unavailable dependency.</summary>
    public static readonly TimeSpan TransientFailureRetryAfter = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Maps exceptions to ProblemDetails: FluentValidation/DataAnnotations ValidationException→400,
    /// BadHttpRequestException (a request that could not be bound)→its status (400/413/415),
    /// DbUpdateConcurrencyException→409, DomainException→its DomainErrorKind (404/403/409/422),
    /// UnauthorizedAccessException→403, UpstreamException→502, a temporarily unavailable dependency (a transient
    /// database failure, a timeout, a failure a registered <see cref="ITransientFailureClassifier"/> recognises)→503
    /// with <c>Retry-After</c>, all others→500. Stack traces only in Development. A request the client aborted gets
    /// no body and logs no error.
    /// </summary>
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken ct)
    {
        // The client went away: there is nobody to answer, and nothing failed on our side.
        if (exception is OperationCanceledException && httpContext.RequestAborted.IsCancellationRequested)
        {
            logger.LogDebug("The client aborted {Method} {Path}", httpContext.Request.Method, httpContext.Request.Path);
            httpContext.Response.StatusCode = StatusCodes.Status499ClientClosedRequest;
            return true;
        }

        int statusCode; string title; string errorCode;
        IReadOnlyList<ProblemError>? errors = null;
        IReadOnlyDictionary<string, object>? parameters = null;

        switch (exception)
        {
            // FluentValidation is what the Application ValidationBehavior throws (not the
            // DataAnnotations type) — this is the common 400 path for request validation. Each failure
            // becomes a ProblemError: camelCase field path, stable code, placeholder params.
            case FluentValidation.ValidationException fvex:
                statusCode = 400; title = "Validation Error"; errorCode = "General.Validation";
                errors = ValidationErrors.From(fvex.Errors);
                break;
            case ValidationException vex:
                statusCode = 400; title = "Validation Error"; errorCode = "General.Validation";
                errors = ValidationErrors.From(vex.ValidationResult);
                break;
            // A request the framework could not bind: malformed JSON, a value of the wrong type, an unknown
            // enum member, a missing body, an oversized body, a wrong content type. AddPlatformWeb makes
            // Minimal APIs throw this in every environment, so it never leaves as an empty 400 (or, in
            // Development, as a 500). The exception carries the status (400/413/415).
            case BadHttpRequestException bhex:
                statusCode = bhex.StatusCode; title = ReasonPhrases.GetReasonPhrase(statusCode);
                errorCode = PlatformProblem.CodeForStatus(statusCode);
                errors = BindingErrors.From(bhex);
                break;
            // Optimistic concurrency (xmin) lost-update → 409 (blueprint §10.3).
            case Microsoft.EntityFrameworkCore.DbUpdateConcurrencyException:
                statusCode = 409; title = "Conflict"; errorCode = "General.ConcurrencyConflict";
                break;
            // Two writes raced for one unique key → 409, not 500: the state the client wanted exists already (or is
            // taken), and reading again shows it. The unique index is the guarantee; this only names the outcome.
            case Exception when UniqueViolations.IsUniqueViolation(exception):
                statusCode = 409; title = "Conflict"; errorCode = "General.Conflict";
                break;
            // A DomainException carries its own DomainErrorKind, mapped to a status in one place —
            // the same mapping ResultExtensions uses for a typed Result/Error. No code-string parsing.
            case DomainException dex:
                statusCode = PlatformProblem.StatusFor(dex.Kind);
                title = dex.Message; errorCode = dex.ErrorCode; parameters = dex.Parameters;
                break;
            case UnauthorizedAccessException:
                statusCode = 403; title = "Forbidden"; errorCode = "General.Forbidden";
                break;
            // An external dependency failed (an email provider, an object store). Only its name reaches the
            // client; its own message, which can carry provider internals, stays in the error log below.
            case UpstreamException uex:
                statusCode = 502; title = "Bad Gateway"; errorCode = "General.UpstreamFailure";
                parameters = new Dictionary<string, object> { ["dependency"] = uex.Dependency };
                break;
            // A dependency of our own (the database, Redis) is temporarily unavailable: the request may succeed
            // when retried, so the client is told when to come back instead of "internal error".
            case Exception when TransientFailures.IsTransient(exception, transientFailureClassifiers):
                statusCode = 503; title = "Service Unavailable"; errorCode = "General.ServiceUnavailable";
                break;
            default:
                statusCode = 500; title = "Internal Server Error"; errorCode = "General.Internal";
                break;
        }

        // Log what happened so it is observable (not just masked in the response). A stack is for a failure of
        // ours; a rejection (4xx) is the code working as designed, and its code and reason tell the whole story.
        if (statusCode >= 500)
        {
            logger.LogError(exception, "Unhandled exception while processing {Method} {Path}",
                httpContext.Request.Method, httpContext.Request.Path);
        }
        else
        {
            logger.LogWarning("Handled {ErrorCode} while processing {Method} {Path}: {Reason}",
                errorCode, httpContext.Request.Method, httpContext.Request.Path, exception.Message);
        }

        var problem = PlatformProblem.Create(statusCode, title, errorCode, parameters, httpContext);
        PlatformProblem.AddErrors(problem, errors);

        if (env.IsDevelopment())
        {
            problem.Extensions["stackTrace"] = exception.ToString();
        }

        // Written directly (not through IProblemDetailsService, which skips clients whose Accept header
        // names neither JSON type) so an error always has a body; serialized with the platform JSON policy.
        httpContext.Response.StatusCode = statusCode;
        if (statusCode == StatusCodes.Status503ServiceUnavailable)
        {
            httpContext.Response.Headers.RetryAfter =
                ((int)TransientFailureRetryAfter.TotalSeconds).ToString(CultureInfo.InvariantCulture);
        }

        await httpContext.Response.WriteAsJsonAsync(problem, (JsonSerializerOptions?)null, MediaTypeNames.Application.ProblemJson, ct);
        return true;
    }
}
