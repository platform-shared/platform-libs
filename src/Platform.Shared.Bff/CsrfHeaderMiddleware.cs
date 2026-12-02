using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Platform.Shared.Bff;

/// <summary>
/// Requires the <c>X-CSRF: 1</c> header on every <c>/api</c> request. The session cookie is already
/// <c>SameSite=Strict</c>; the header adds the common BFF defence on top: a cross-site page cannot set a custom header
/// without a CORS preflight, which the BFF never grants. A request without it is refused with 403 and the platform
/// problem body (<see cref="ErrorCode"/>). Runs after authorization, so an anonymous request still gets its 401 first.
/// </summary>
public sealed class CsrfHeaderMiddleware(RequestDelegate next, IProblemDetailsService problemDetails)
{
    /// <summary>The header every <c>/api</c> request carries.</summary>
    public const string HeaderName = "X-CSRF";

    /// <summary>The header's one accepted value.</summary>
    public const string HeaderValue = "1";

    /// <summary>The error code of a request without the header.</summary>
    public const string ErrorCode = "Bff.CsrfHeaderMissing";

    private static readonly PathString ApiPath = new("/api");

    /// <summary>Passes the request on, or answers it 403 when it is an <c>/api</c> request without the header.</summary>
    public async Task InvokeAsync(HttpContext context)
    {
        if (!context.Request.Path.StartsWithSegments(ApiPath)
            || context.Request.Headers[HeaderName] == HeaderValue)
        {
            await next(context);
            return;
        }

        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        await problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = context,
            ProblemDetails = new ProblemDetails
            {
                Status = StatusCodes.Status403Forbidden,
                Title = $"The {HeaderName} header is required on API requests.",
                Extensions = { ["errorCode"] = ErrorCode }
            }
        });
    }
}
