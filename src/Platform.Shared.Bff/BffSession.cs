namespace Platform.Shared.Bff;

/// <summary>
/// A server-side BFF session, kept in Redis. The browser only ever holds a random secret in an HttpOnly cookie
/// (<see cref="SessionSecret"/>); the OAuth tokens never leave the BFF.
/// </summary>
public sealed record BffSession
{
    /// <summary>The session's own id (a UUIDv7), the value the logs carry: it opens nothing.</summary>
    public required string SessionId { get; init; }

    /// <summary>The session's key in Redis: the SHA-256 of the cookie's secret.</summary>
    public required string StoreKey { get; init; }

    /// <summary>The access token attached to every proxied request as a Bearer token.</summary>
    public required string AccessToken { get; init; }

    /// <summary>The refresh token the access token is renewed with; the sign-out revokes it.</summary>
    public required string RefreshToken { get; init; }

    /// <summary>
    /// When the access token expires; within <see cref="BffOptions.RefreshWindow"/> of it a proxied request renews the
    /// token first.
    /// </summary>
    public required DateTimeOffset AccessTokenExpiresAtUtc { get; init; }

    /// <summary>The signed-in account's id (the tokens' subject).</summary>
    public required string UserId { get; init; }

    /// <summary>When the session began — the sign-in; its cap (<see cref="BffOptions.SessionAbsoluteExpiration"/>) counts from it.</summary>
    public required DateTimeOffset SignedInAtUtc { get; init; }
}
