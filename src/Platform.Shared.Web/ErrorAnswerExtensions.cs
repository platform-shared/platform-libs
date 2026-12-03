using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace Platform.Shared.Web;

/// <summary>A route's own refusals in the API document: their statuses and the error codes they carry.</summary>
public static class ErrorAnswerExtensions
{
    /// <summary>
    /// Declares a refusal the route answers — a status of 400 or more, the platform's problem as its body — and the
    /// <c>errorCode</c> values it carries (a domain's constants, <c>Order.AlreadyShipped</c>), which the API document
    /// names on that answer beside those the platform gives any route by its status.
    /// </summary>
    /// <param name="route">The route.</param>
    /// <param name="statusCode">The refusal's status, 400 or more.</param>
    /// <param name="codes">The error codes it carries, at least one.</param>
    public static RouteHandlerBuilder ProducesError(this RouteHandlerBuilder route, int statusCode, params string[] codes)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(statusCode, StatusCodes.Status400BadRequest);
        ArgumentOutOfRangeException.ThrowIfZero(codes.Length);
        return route.ProducesProblem(statusCode).WithMetadata(new ErrorAnswerCodes(statusCode, codes));
    }
}

/// <summary>The error codes a route declares for one of its refusals.</summary>
/// <param name="StatusCode">The refusal's status.</param>
/// <param name="Codes">The codes it carries.</param>
internal sealed record ErrorAnswerCodes(int StatusCode, IReadOnlyList<string> Codes);
