using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Net.Mime;
using System.Text.Json;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Platform.Shared.Web;

/// <summary>
/// Centralized exception handler. Maps known exceptions to RFC 7807 ProblemDetails responses.
/// No try/catch in endpoints — all errors flow through this single handler.
/// An answer carries the exception's stack only where the deployment says so (<see cref="DiagnosticsOptions.StackTraces"/>).
/// </summary>
public sealed class GlobalExceptionHandler(
    IOptions<DiagnosticsOptions> diagnostics,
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
    /// with <c>Retry-After</c>, all others→500. A request the client aborted gets no body and logs no error.
    /// </summary>
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken ct)
    {
        // The client went away: there is nobody to answer, and nothing failed on our side.
        if (exception is OperationCanceledException && httpContext.RequestAborted.IsCancellationRequested)
        {
            ExceptionLog.ClientAborted(logger, httpContext.Request.Method, httpContext.Request.Path);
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
                // The endpoint the failure came from: the exception handler clears the request's own before it runs.
                var endpoint = httpContext.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerFeature>()?.Endpoint
                    ?? httpContext.GetEndpoint();
                errors = BindingErrors.From(
                    bhex, endpoint?.Metadata.GetMetadata<Microsoft.AspNetCore.Http.Metadata.IAcceptsMetadata>()?.RequestType);
                break;
            // Optimistic concurrency (xmin) lost-update → 409.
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
            ExceptionLog.Unhandled(logger, exception, httpContext.Request.Method, httpContext.Request.Path);
        }
        else
        {
            // A binding failure's message quotes the value the client sent (the framework's `from "…"`), so what was
            // wrong is told by the fields it names instead; any other reason is the platform's own text.
            var reason = exception is BadHttpRequestException
                ? string.Join(", ", (errors ?? []).Select(error => error.Field ?? error.Code))
                : exception.Message;
            ExceptionLog.Rejected(logger, errorCode, httpContext.Request.Method, httpContext.Request.Path, reason);
        }

        var problem = PlatformProblem.Create(statusCode, title, errorCode, parameters, httpContext);
        PlatformProblem.AddErrors(problem, errors);

        if (diagnostics.Value.StackTraces)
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

/// <summary>The lines <see cref="GlobalExceptionHandler"/> writes.</summary>
internal static partial class ExceptionLog
{
    [LoggerMessage(Level = LogLevel.Debug, Message = "The client aborted {Method} {Path}")]
    public static partial void ClientAborted(ILogger logger, string method, PathString path);

    [LoggerMessage(Level = LogLevel.Error, Message = "Unhandled exception while processing {Method} {Path}")]
    public static partial void Unhandled(ILogger logger, Exception exception, string method, PathString path);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Handled {ErrorCode} while processing {Method} {Path}: {Reason}")]
    public static partial void Rejected(ILogger logger, string errorCode, string method, PathString path, string reason);
}
