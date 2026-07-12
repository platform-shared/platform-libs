using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Hosting;
using Platform.Shared.Kernel;

namespace Platform.Shared.Web;

/// <summary>
/// Centralized exception handler. Maps known exceptions to RFC 7807 ProblemDetails responses.
/// No try/catch in endpoints — all errors flow through this single handler.
/// </summary>
public sealed class GlobalExceptionHandler : IExceptionHandler
{
    private readonly IHostEnvironment _env;

    public GlobalExceptionHandler(IHostEnvironment env)
    {
        _env = env;
    }

    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken ct)
    {
        var (statusCode, title, errorCode, errors, parameters) = exception switch
        {
            ValidationException vex => (400, "Validation Error", "General.Validation",
                vex.ValidationResult?.MemberNames
                    .ToDictionary(m => m, _ => new[] { vex.ValidationResult.ErrorMessage ?? "Invalid value" })
                    ?? new Dictionary<string, string[]>(),
                null),

            DomainException dex => (dex.ErrorCode.EndsWith(".NotFound") ? 404 : 409,
                dex.Message, dex.ErrorCode, null, dex.Parameters),

            Microsoft.EntityFrameworkCore.DbUpdateConcurrencyException => (409,
                "Concurrency conflict — data was modified by another operation", "General.ConcurrencyConflict", null, null),

            UnauthorizedAccessException => (403, "Forbidden", "General.Forbidden", null, null),

            _ => (500, "Internal Server Error", "General.Internal", null, null)
        };

        var problem = new ProblemDetails
        {
            Type = $"https://developer.platform.com/errors/{errorCode.ToLowerInvariant().Replace('.', '/')}",
            Title = title,
            Status = statusCode,
            Extensions = new Dictionary<string, object?>
            {
                ["errorCode"] = errorCode,
                ["traceId"] = httpContext.TraceIdentifier
            }
        };

        if (errors is not null)
        {
            problem.Extensions["errors"] = errors;
        }

        if (parameters is not null)
        {
            problem.Extensions["params"] = parameters;
        }

        // Stack trace only in Development
        if (_env.IsDevelopment())
        {
            problem.Extensions["stackTrace"] = exception.ToString();
        }

        httpContext.Response.StatusCode = statusCode;
        await httpContext.Response.WriteAsJsonAsync(problem, ct);

        return true;
    }
}