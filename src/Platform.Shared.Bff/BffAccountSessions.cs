using Microsoft.Extensions.Logging;

namespace Platform.Shared.Bff;

/// <summary>
/// Ends every session of an account at once — when the identity provider takes the account's access away (a ban, a
/// closed account, a revoked role), which the application learns from its own events. The next request of any of them
/// is a 401. Ending sessions that are already gone changes nothing, so a repeated event is harmless.
/// </summary>
public sealed class BffAccountSessions(ISessionStore sessionStore, ILogger<BffAccountSessions> logger)
{
    /// <summary>Deletes every session of <paramref name="accountId"/> (the tokens' subject) and writes how many ended.</summary>
    public async Task EndAllAsync(string accountId, CancellationToken ct = default)
    {
        var ended = await sessionStore.DeleteAccountSessionsAsync(accountId, ct);
        BffLog.AccountSessionsEnded(logger, accountId, ended);
    }
}
