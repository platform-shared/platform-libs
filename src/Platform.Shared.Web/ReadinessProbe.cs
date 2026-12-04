namespace Platform.Shared.Web;

/// <summary>
/// A process probing its own readiness for a container's health check. A chiseled image has no shell and no HTTP tool,
/// so the image's <c>HEALTHCHECK</c> runs the service itself with <see cref="Flag"/>: that short-lived process asks the
/// running one's <c>/ready</c> on the loopback and exits — 0 on a success status (ready, or degraded: a soft dependency
/// down still serves), 1 otherwise — without building a host. It is the first statement of a service's
/// <c>Program.cs</c>: <c>if (await ReadinessProbe.RunIfAskedAsync(args) is { } exitCode) return exitCode;</c>
/// </summary>
public static class ReadinessProbe
{
    /// <summary>The argument that makes the process probe the running one instead of starting.</summary>
    public const string Flag = "--healthcheck";

    /// <summary>How long the probe waits for the answer — less than a container health check's own timeout.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(4);

    /// <summary>
    /// Probes the running process when <paramref name="args"/> holds <see cref="Flag"/> and returns the exit code;
    /// returns null otherwise, and the process starts as usual.
    /// </summary>
    public static async Task<int?> RunIfAskedAsync(string[] args)
    {
        if (!args.Contains(Flag, StringComparer.Ordinal))
        {
            return null;
        }

        var address = ReadyAddress(
            Environment.GetEnvironmentVariable("ASPNETCORE_URLS"),
            Environment.GetEnvironmentVariable("ASPNETCORE_HTTP_PORTS"));
        return await ProbeAsync(address);
    }

    /// <summary>
    /// The running process's <c>/ready</c> on the loopback, at the port Kestrel listens on: the first plain-http entry of
    /// <c>ASPNETCORE_URLS</c>, else the first of <c>ASPNETCORE_HTTP_PORTS</c> (the .NET images set 8080), else Kestrel's
    /// default, 5000 — the order Kestrel itself applies.
    /// </summary>
    public static Uri ReadyAddress(string? urls, string? httpPorts)
    {
        var port = FirstHttpPort(urls) ?? FirstPort(httpPorts) ?? 5000;
        return new Uri($"http://127.0.0.1:{port}{ProbeEndpoint.ReadinessPath}");
    }

    /// <summary>
    /// Asks <paramref name="ready"/> once: 0 on a success status, 1 on any other answer, an unreachable process or a
    /// timeout — a health check knows only those two (2 is reserved). A failure writes one line, which the container's
    /// health log keeps.
    /// </summary>
    public static async Task<int> ProbeAsync(Uri ready, TimeSpan? timeout = null)
    {
        try
        {
            using var http = new HttpClient { Timeout = timeout ?? Timeout };
            using var response = await http.GetAsync(ready);
            if (response.IsSuccessStatusCode)
            {
                return 0;
            }

            Console.Out.WriteLine($"not ready: {(int)response.StatusCode}");
            return 1;
        }
        catch (Exception exception)
        {
            // Whatever goes wrong is "not ready": an unhandled exception would exit with a code a health check does
            // not define.
            Console.Out.WriteLine($"not ready: {exception.GetType().Name}");
            return 1;
        }
    }

    private static int? FirstHttpPort(string? urls)
    {
        foreach (var entry in (urls ?? string.Empty).Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            // Kestrel's wildcard hosts (+, *) are no host Uri parses.
            var normalized = entry.Replace("://+", "://localhost", StringComparison.Ordinal)
                .Replace("://*", "://localhost", StringComparison.Ordinal);
            if (Uri.TryCreate(normalized, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttp)
            {
                return uri.Port;
            }
        }

        return null;
    }

    private static int? FirstPort(string? ports)
    {
        var first = (ports ?? string.Empty).Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault();
        return int.TryParse(first, out var port) ? port : null;
    }
}
