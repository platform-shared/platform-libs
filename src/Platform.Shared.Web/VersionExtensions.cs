using System.Reflection;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Platform.Shared.Web;

/// <summary>A running process's build, as <c>GET /version</c> answers it.</summary>
/// <param name="Service">The process's name.</param>
/// <param name="Version">Its version, the commit cut off.</param>
/// <param name="Commit">The commit it was built from; null when its build stamped none.</param>
/// <param name="BuildTimeUtc">When it was built — its assembly file's time; null when that cannot be read.</param>
/// <param name="Environment">The name of the environment it runs in.</param>
public sealed record PlatformVersionInfo(
    string Service,
    string Version,
    string? Commit,
    DateTimeOffset? BuildTimeUtc,
    string Environment)
{
    /// <summary>
    /// The version metadata of a build: <paramref name="assembly"/>'s
    /// <see cref="AssemblyInformationalVersionAttribute"/> (stamped by CI as <c>&lt;version&gt;+&lt;gitSha&gt;</c>)
    /// and its file time as the build time. <c>/version</c> describes the entry assembly; a process that reports its
    /// own version elsewhere too (an operations overview) names its own assembly, so both say the same — the entry
    /// assembly of a test host is the test runner.
    /// </summary>
    public static PlatformVersionInfo FromAssembly(Assembly assembly, string? serviceName, string environment)
    {
        var name = serviceName ?? assembly.GetName().Name ?? "unknown";

        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? assembly.GetName().Version?.ToString()
            ?? "0.0.0";

        var (version, commit) = VersionExtensions.ParseInformationalVersion(informational);

        DateTimeOffset? buildTimeUtc = null;
        try
        {
            var location = assembly.Location;
            if (!string.IsNullOrEmpty(location) && File.Exists(location))
            {
                buildTimeUtc = File.GetLastWriteTimeUtc(location);
            }
        }
        catch
        {
            // Build time is best-effort metadata — never fail the endpoint over it.
        }

        return new PlatformVersionInfo(name, version, commit, buildTimeUtc, environment);
    }
}

/// <summary>
/// Standard version endpoint: <c>GET /version</c> returns the service's name, version,
/// git commit, build time and environment. The data comes from the entry assembly's
/// <see cref="AssemblyInformationalVersionAttribute"/> (stamped by CI as
/// <c>&lt;version&gt;+&lt;gitSha&gt;</c>), is computed once at startup, and is public
/// operational metadata alongside <c>/health</c>. An operations overview can fan these out across
/// services to show which versions run together.
/// </summary>
public static class VersionExtensions
{
    /// <summary>
    /// Maps <c>GET /version</c>. The version info is built once here (at startup) and
    /// captured, so requests never recompute it. Pass <paramref name="serviceName"/> to
    /// override the name derived from the entry assembly.
    /// </summary>
    public static IEndpointRouteBuilder MapPlatformVersion(
        this WebApplication app,
        string? serviceName = null)
    {
        var info = PlatformVersionInfo.FromAssembly(
            Assembly.GetEntryAssembly() ?? Assembly.GetCallingAssembly(), serviceName, app.Environment.EnvironmentName);
        app.MapGet("/version", () => TypedResults.Ok(info))
            .AllowAnonymous()
            .WithMetadata(NoDependencyEndpoint.Marker)
            .WithName("GetVersion")
            .WithSummary("Tell the process's build")
            .WithDescription("The process's name, its version, the commit it was built from, its build time and its environment.")
            .WithTags(PlatformApiTags.Platform);
        return app;
    }

    /// <summary>
    /// Splits an informational version into its SemVer part and the optional git commit.
    /// CI stamps the attribute as <c>&lt;version&gt;+&lt;gitSha&gt;</c>; a bare version
    /// yields a null commit.
    /// </summary>
    public static (string Version, string? Commit) ParseInformationalVersion(string informational)
    {
        if (string.IsNullOrWhiteSpace(informational))
        {
            return ("0.0.0", null);
        }

        var plus = informational.IndexOf('+');
        return plus < 0
            ? (informational, null)
            : (informational[..plus], informational[(plus + 1)..]);
    }
}
