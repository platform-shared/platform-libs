namespace Platform.Shared.Kernel.Primitives;

/// <summary>
/// The <c>errorCode</c> values the platform answers by itself, beside a domain's own: a client branches on them and
/// localizes them, and a route names those it may answer in its API document by these constants.
/// </summary>
public static class PlatformErrorCodes
{
    /// <summary>400: a validator refused the request's values; its fields' entries are in <c>errors</c>.</summary>
    public const string Validation = "General.Validation";

    /// <summary>400: the request could not be read — malformed JSON, a value of the wrong type; its fields are in <c>errors</c>.</summary>
    public const string BadRequest = "General.BadRequest";

    /// <summary>401: no caller signed in, or a caller whose token names no account.</summary>
    public const string Unauthorized = "General.Unauthorized";

    /// <summary>403: a signed-in caller the route's policy refuses.</summary>
    public const string Forbidden = "General.Forbidden";

    /// <summary>404: no route at the path.</summary>
    public const string NotFound = "General.NotFound";

    /// <summary>405: the path takes another method.</summary>
    public const string MethodNotAllowed = "General.MethodNotAllowed";

    /// <summary>409: two writes raced for one unique key — reading again shows the state the request wanted, or who took it.</summary>
    public const string Conflict = "General.Conflict";

    /// <summary>
    /// 409: what the request read was changed by another request before it saved — an aggregate's row version; the
    /// client reads again and decides anew.
    /// </summary>
    public const string ConcurrencyConflict = "General.ConcurrencyConflict";

    /// <summary>413: the request's body is larger than its route takes.</summary>
    public const string PayloadTooLarge = "General.PayloadTooLarge";

    /// <summary>415: the request's body is of a media type its route does not take.</summary>
    public const string UnsupportedMediaType = "General.UnsupportedMediaType";

    /// <summary>429: the caller's limit is spent for now; <c>Retry-After</c> says when to come back.</summary>
    public const string TooManyRequests = "General.TooManyRequests";

    /// <summary>502: a dependency outside the platform failed or could not be reached; <c>params.dependency</c> names it.</summary>
    public const string UpstreamFailure = "General.UpstreamFailure";

    /// <summary>503: a dependency of the process's own is unavailable for now; <c>Retry-After</c> says when to come back.</summary>
    public const string ServiceUnavailable = "General.ServiceUnavailable";

    /// <summary>500: a failure of the process's own; its <c>traceId</c> finds it in the log.</summary>
    public const string Internal = "General.Internal";

    /// <summary>Any other error status the framework answered with.</summary>
    public const string Error = "General.Error";
}
