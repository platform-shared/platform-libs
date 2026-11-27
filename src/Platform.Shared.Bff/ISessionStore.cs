namespace Platform.Shared.Bff;

/// <summary>The server-side session store.</summary>
public interface ISessionStore
{
    /// <summary>The session under this key, or null when there is none (never created, expired, deleted).</summary>
    Task<BffSession?> GetAsync(string storeKey, CancellationToken ct = default);

    /// <summary>Creates or replaces a session, with a sliding expiration.</summary>
    Task SaveAsync(BffSession session, CancellationToken ct = default);

    /// <summary>Deletes a session.</summary>
    Task DeleteAsync(string storeKey, CancellationToken ct = default);
}
