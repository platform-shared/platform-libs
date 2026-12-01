namespace Platform.Shared.Web;

/// <summary>
/// Marks an endpoint the platform maps that answers from the process alone (<c>/health</c>, <c>/version</c>): no dependency
/// of its can be unavailable, so its API document names no 503.
/// </summary>
internal sealed class NoDependencyEndpoint
{
    public static readonly NoDependencyEndpoint Marker = new();

    private NoDependencyEndpoint()
    {
    }
}
