using System.Diagnostics;

namespace Platform.Shared.Testing;

/// <summary>
/// Waits for an asynchronous outcome (a message delivered through the broker, an outbox flushed): polls the
/// condition until it holds or the timeout passes. Assert on the returned value, so a timeout fails the test
/// with the test's own message.
/// </summary>
public static class Eventually
{
    /// <summary>The wait used when a test names none: long enough for a broker round trip on a busy machine.</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(20);

    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(100);

    /// <summary>
    /// Whether <paramref name="condition"/> came to hold within <paramref name="timeout"/> (<see cref="DefaultTimeout"/>
    /// unless named), asked every 100 ms.
    /// </summary>
    public static Task<bool> TrueAsync(Func<bool> condition, TimeSpan? timeout = null)
        => TrueAsync(() => Task.FromResult(condition()), timeout);

    /// <inheritdoc cref="TrueAsync(Func{bool}, TimeSpan?)"/>
    public static async Task<bool> TrueAsync(Func<Task<bool>> condition, TimeSpan? timeout = null)
    {
        var limit = timeout ?? DefaultTimeout;
        // Elapsed time, not the time of day: a monotonic stopwatch, which a clock's change cannot shift.
        var waited = Stopwatch.StartNew();
        while (waited.Elapsed < limit)
        {
            if (await condition())
            {
                return true;
            }

            await Task.Delay(PollInterval);
        }

        return false;
    }
}
