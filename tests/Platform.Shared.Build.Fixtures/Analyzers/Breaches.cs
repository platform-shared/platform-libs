using System.Text;
using Microsoft.Extensions.Logging;

namespace Elsewhere;

/// <summary>
/// The analyzers' rules: a namespace not of its folder, an unnecessary using, a token not passed on, a parameter nobody
/// uses, a log line that is not a [LoggerMessage] method, and a compiler warning.
/// </summary>
public static class Breaches
{
    public static async Task WaitAsync(CancellationToken ct) => await Task.Delay(1);

    public static int Twice(int value) => Doubled(value, 0);

    private static int Doubled(int value, int unused) => value * 2;

    public static void Log(ILogger logger) => logger.LogInformation("Something happened");

    public static void Warn()
    {
        int never;
    }
}
