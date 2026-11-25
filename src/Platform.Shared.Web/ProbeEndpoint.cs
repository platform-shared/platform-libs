namespace Platform.Shared.Web;

/// <summary>
/// Marks a probe the platform maps (<c>/health</c>, <c>/ready</c>): a container's health check asks it twice a minute,
/// so the request log writes one that answers at Debug, and one that fails as any failed request.
/// </summary>
internal sealed class ProbeEndpoint
{
    public static readonly ProbeEndpoint Marker = new();

    private ProbeEndpoint()
    {
    }
}
