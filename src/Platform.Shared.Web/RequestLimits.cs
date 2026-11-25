namespace Platform.Shared.Web;

/// <summary>
/// The platform's limit on a request's body. Every process registered with <c>AddPlatformWeb</c> accepts at most
/// <see cref="DefaultBodyBytes"/> on any route; a route that takes more declares it with ASP.NET Core's own
/// <c>RequestSizeLimitAttribute</c> as metadata (<c>.WithMetadata(new RequestSizeLimitAttribute(bytes))</c>), a proxied
/// route with its route's <c>MaxRequestBodySize</c>. A larger body is refused with 413 <c>General.PayloadTooLarge</c>
/// as it is read, before it is buffered or bound.
/// </summary>
public static class RequestLimits
{
    /// <summary>The largest body a route accepts unless it declares more, in bytes (64 KB).</summary>
    public const long DefaultBodyBytes = 64 * 1024;
}
