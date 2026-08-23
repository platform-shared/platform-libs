using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Hosting;
using Platform.Shared.Kernel.Primitives;

namespace Platform.Shared.Web;

/// <summary>
/// Centralized exception handler. Maps known exceptions to RFC 7807 ProblemDetails responses.
/// No try/catch in endpoints — all errors flow through this single handler.
/// Stack traces are only included in Development environment.
/// </summary>
public sealed class GlobalExceptionHandler(IHostEnvironment env) : IExceptionHandler
{
    /// <summary>
    /// Maps exceptions to ProblemDetails: ValidationException→400, DomainException→404/409,
    /// UnauthorizedAccessException→403, all others→500. Stack traces only in Development.
    /// </summary>
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken ct)
    {
        int statusCode; string title; string errorCode;
        Dictionary<string, string[]>? errors = null;
        IReadOnlyDictionary<string, object>? parameters = null;

        switch (exception)
        {
            case ValidationException vex:
                statusCode = 400; title = "Validation Error"; errorCode = "General.Validation";
                errors = vex.ValidationResult?.MemberNames
                    .ToDictionary(m => m, _ => new[] { vex.ValidationResult!.ErrorMessage ?? "Invalid value" })
                    ?? [];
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
