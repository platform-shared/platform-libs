using Microsoft.Extensions.Logging;

namespace Platform.Shared.Testing;

/// <summary>Quiet logging for the host an integration test boots (a WebApplicationFactory or a generic host).</summary>
public static class TestLoggingExtensions
{
    /// <summary>
    /// Console only, Warning and above: the application's own warnings and errors stay visible, framework
    /// chatter does not. Name the <paramref name="silencedCategories"/> a test provokes on purpose (e.g.
    /// <c>"MassTransit"</c> in a test of failing consumers), so expected failures do not read as problems.
    /// </summary>
    public static ILoggingBuilder AddPlatformTestLogging(this ILoggingBuilder logging, params string[] silencedCategories)
    {
        logging.ClearProviders();
        logging.AddConsole();
        logging.SetMinimumLevel(LogLevel.Warning);

        foreach (var category in silencedCategories)
        {
            logging.AddFilter(category, LogLevel.None);
        }

        return logging;
    }
}
