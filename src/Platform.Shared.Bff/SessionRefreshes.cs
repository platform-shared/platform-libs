using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;

namespace Platform.Shared.Bff;

/// <summary>
/// One refresh per session in flight in this process: the parallel requests of a page whose access token is due all
/// await the one refresh the first of them started. Without it each would refresh, and every refresh mints a new refresh
/// token — the session keeps one, the others stay live until they expire, and a sign-out revokes none of them. The
/// refresh runs in a scope of its own and with no request's cancellation, so the first request ending does not end it for
/// the others; each waiter is cancelled by its own request. The entry goes when its refresh ends, whatever the outcome.
/// Across instances the identity provider still accepts a refresh token just redeemed for a short while, so a rare double
/// refresh fails nothing.
/// </summary>
internal sealed class SessionRefreshes(IServiceScopeFactory scopes)
{
    private readonly ConcurrentDictionary<string, Lazy<Task<string?>>> _inFlight = new();

    /// <summary>The refreshes running now.</summary>
    internal int InFlight => _inFlight.Count;

    /// <summary>The session's fresh access token, from the refresh in flight or a new one; null when the session is dead.</summary>
    public Task<string?> RefreshAsync(BffSession session, CancellationToken ct)
    {
        Lazy<Task<string?>>? mine = null;
        mine = new Lazy<Task<string?>>(() => RunAsync(session, mine!));
        return _inFlight.GetOrAdd(session.SessionId, mine).Value.WaitAsync(ct);
    }

    private async Task<string?> RunAsync(BffSession session, Lazy<Task<string?>> entry)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<TokenService>().RefreshStoredAsync(session);
        }
        finally
        {
            _inFlight.TryRemove(new KeyValuePair<string, Lazy<Task<string?>>>(session.SessionId, entry));
        }
    }
}
