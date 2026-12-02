namespace Platform.Shared.Bff;

/// <summary>The server-side session store; each session is kept under its account too, so they can be ended together.</summary>
public interface ISessionStore
{
    /// <summary>
    /// The session under this key, or null when there is none (never created, expired, past its cap, deleted); reading it
    /// renews nothing.
    /// </summary>
    Task<BffSession?> GetAsync(string storeKey, CancellationToken ct = default);

    /// <summary>
    /// Renews a session's idle time — a person used it — never past its cap. False when it is gone or past its cap.
    /// </summary>
    Task<bool> RenewAsync(BffSession session, CancellationToken ct = default);

    /// <summary>Creates or replaces a session — a sign-in's — with a sliding expiration and its cap, under its account.</summary>
    /// <exception cref="InvalidOperationException">When the session is past its cap already.</exception>
    Task SaveAsync(BffSession session, CancellationToken ct = default);

    /// <summary>
    /// Replaces a session that still exists — a refresh's new tokens — keeping its expiry: a refresh is no person's use.
    /// False, and nothing written, when it no longer does: it was signed out or ended while the refresh ran, and a refresh
    /// never brings a session back.
    /// </summary>
    Task<bool> ReplaceAsync(BffSession session, CancellationToken ct = default);

    /// <summary>Deletes a session and drops it from its account's index; a session already gone is no error.</summary>
    Task DeleteAsync(BffSession session, CancellationToken ct = default);

    /// <summary>Deletes every session of an account (the tokens' subject); how many there were.</summary>
    Task<int> DeleteAccountSessionsAsync(string accountId, CancellationToken ct = default);
}
