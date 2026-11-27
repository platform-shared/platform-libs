namespace Platform.Shared.Bff;

/// <summary>
/// The token lifecycle of a BFF session: a fresh access token for the proxy (refreshed when near expiry) and revocation
/// at sign-out.
/// </summary>
public interface ITokenService
{
    /// <summary>
    /// A fresh access token for the session, refreshed when it is near expiry. Null when the identity provider no longer
    /// accepts the refresh token (revoked, expired, the account banned): the session is dead and the user must sign in
    /// again. Throws <c>UpstreamException</c> when the identity provider cannot serve the refresh: the session itself is
    /// still valid.
    /// </summary>
    Task<string?> GetFreshAccessTokenAsync(BffSession session, CancellationToken ct = default);

    /// <summary>
    /// Revokes the session's refresh token at the identity provider — best effort: a failure is logged, never thrown,
    /// because the session is already gone on the BFF side.
    /// </summary>
    Task RevokeAsync(BffSession session, CancellationToken ct = default);

    /// <summary>
    /// Whether the identity provider's configuration can be read — what sending the browser to end its sign-in needs.
    /// False, with a Warning, when it cannot be reached; never thrown, because the session is already gone on the BFF side.
    /// </summary>
    Task<bool> CanReachProviderAsync(CancellationToken ct = default);
}
