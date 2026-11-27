namespace Platform.Shared.Bff;

/// <summary>The server-side session store; each session is kept under its account too, so they can be ended together.</summary>
public interface ISessionStore
{
    /// <summary>The session under this key, or null when there is none (never created, expired, deleted).</summary>
    Task<BffSession?> GetAsync(string storeKey, CancellationToken ct = default);

    /// <summary>Creates or replaces a session — a sign-in's — with a sliding expiration, under its account.</summary>
    Task SaveAsync(BffSession session, CancellationToken ct = default);

    /// <summary>
    /// Replaces a session that still exists — a refresh's new tokens. False, and nothing written, when it no longer does:
    /// it was signed out or ended while the refresh ran, and a refresh never brings a session back.
    /// </summary>
    Task<bool> ReplaceAsync(BffSession session, CancellationToken ct = default);

    /// <summary>Deletes a session.</summary>
    Task DeleteAsync(BffSession session, CancellationToken ct = default);

    /// <summary>Deletes every session of an account (the tokens' subject); how many there were.</summary>
    Task<int> DeleteAccountSessionsAsync(string accountId, CancellationToken ct = default);
}
