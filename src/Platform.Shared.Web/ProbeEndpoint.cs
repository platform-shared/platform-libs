using Microsoft.AspNetCore.Http;

namespace Platform.Shared.Web;

/// <summary>
/// Marks a probe the platform maps (<c>/health</c>, <c>/ready</c>): a container's health check asks it twice a minute,
/// so the request log writes one that answers at Debug, and one that fails as any failed request; and no probe is a
/// trace of its own.
/// </summary>
internal sealed class ProbeEndpoint
{
    /// <summary>Liveness: the process runs.</summary>
    public const string LivenessPath = "/health";

    /// <summary>Readiness: the process's own dependencies hold.</summary>
    public const string ReadinessPath = "/ready";

    public static readonly ProbeEndpoint Marker = new();

    private ProbeEndpoint()
    {
    }

    /// <summary>
    /// Whether a request asks a probe, by its path alone — for a step that runs before routing has found the endpoint and
    /// its <see cref="Marker"/>.
    /// </summary>
    public static bool IsProbe(PathString path)
        => path.Equals(LivenessPath, StringComparison.OrdinalIgnoreCase)
           || path.Equals(ReadinessPath, StringComparison.OrdinalIgnoreCase);
}
