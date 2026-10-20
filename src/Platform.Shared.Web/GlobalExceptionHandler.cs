using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Platform.Shared.Kernel.Primitives;

namespace Platform.Shared.Web;

/// <summary>
/// Centralized exception handler. Maps known exceptions to RFC 7807 ProblemDetails responses.
/// No try/catch in endpoints — all errors flow through this single handler.
/// Stack traces are only included in Development environment.
/// </summary>
public sealed class GlobalExceptionHandler(IHostEnvironment env, ILogger<GlobalExceptionHandler> logger) : IExceptionHandler
{
    /// <summary>
    /// Maps exceptions to ProblemDetails: FluentValidation/DataAnnotations ValidationException→400,
    /// DbUpdateConcurrencyException→409, DomainException→404/409, UnauthorizedAccessException→403,
    /// all others→500. Stack traces only in Development.
    /// </summary>
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken ct)
    {
        int statusCode; string title; string errorCode;
        Dictionary<string, string[]>? errors = null;
        IReadOnlyDictionary<string, object>? parameters = null;

        switch (exception)
        {
            // FluentValidation is what the Application ValidationBehavior throws (not the
            // DataAnnotations type) — this is the common 400 path for request validation.
            case FluentValidation.ValidationException fvex:
                statusCode = 400; title = "Validation Error"; errorCode = "General.Validation";
                errors = fvex.Errors
                    .GroupBy(e => e.PropertyName)
                    .ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage).ToArray());
                break;
            case ValidationException vex:
                statusCode = 400; title = "Validation Error"; errorCode = "General.Validation";
                errors = vex.ValidationResult?.MemberNames
                    .ToDictionary(m => m, _ => new[] { vex.ValidationResult!.ErrorMessage ?? "Invalid value" })
                    ?? [];
                break;
            // Optimistic concurrency (xmin) lost-update → 409 (blueprint §10.3).
            case Microsoft.EntityFrameworkCore.DbUpdateConcurrencyException:
                statusCode = 409; title = "Conflict"; errorCode = "General.ConcurrencyConflict";
                break;
            case DomainException dex:
                statusCode = dex.ErrorCode.EndsWith(".NotFound") ? 404 : 409;
                title = dex.Message; errorCode = dex.ErrorCode; parameters = dex.Parameters;
                break;
            case UnauthorizedAccessException:
                statusCode = 403; title = "Forbidden"; errorCode = "General.Forbidden";
                break;
            default:
                statusCode = 500; title = "Internal Server Error"; errorCode = "General.Internal";
                break;
        }

        // Log the exception so it is observable in logs (not just masked in the response).
        if (statusCode >= 500)
        {
            logger.LogError(exception, "Unhandled exception while processing {Method} {Path}",
                httpContext.Request.Method, httpContext.Request.Path);
        }
        else
        {
            logger.LogWarning(exception, "Handled {ErrorCode} while processing {Method} {Path}",
                errorCode, httpContext.Request.Method, httpContext.Request.Path);
        }

        var problem = new ProblemDetails
        {
            Type = $"https://developer.platform.com/errors/{errorCode.ToLowerInvariant().Replace('.', '/')}",
            Title = title,
            Status = statusCode,
            Extensions = new Dictionary<string, object?> { ["errorCode"] = errorCode, ["traceId"] = httpContext.TraceIdentifier }
        };

        if (errors is { Count: > 0 })
        {
            problem.Extensions["errors"] = errors;
        }

        if (parameters is not null)
        {
            problem.Extensions["params"] = parameters;
        }

        if (env.IsDevelopment())
        {
            problem.Extensions["stackTrace"] = exception.ToString();
        }

        httpContext.Response.StatusCode = statusCode;
        await httpContext.Response.WriteAsJsonAsync(problem, ct);
        return true;
    }
}
