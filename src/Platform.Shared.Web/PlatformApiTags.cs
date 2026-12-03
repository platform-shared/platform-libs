namespace Platform.Shared.Web;

/// <summary>
/// The tags of the platform's own routes in a process's API document, each described there by the platform; a process
/// tags its own routes by the resource they serve.
/// </summary>
public static class PlatformApiTags
{
    /// <summary>The probes and the build of a process: <c>/health</c>, <c>/ready</c>, <c>/version</c>.</summary>
    public const string Platform = "Platform";

    /// <summary>A backend-for-frontend's sign-in and sign-out: the browser's navigations, each answered by a redirect.</summary>
    public const string SignIn = "Sign-in";
}
