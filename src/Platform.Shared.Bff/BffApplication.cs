namespace Platform.Shared.Bff;

/// <summary>
/// What tells one backend-for-frontend from another — given in code by the application, not by its configuration.
/// </summary>
public sealed record BffApplication
{
    /// <summary>
    /// The application's name: the Data Protection application its key ring belongs to, and the leading segment of its
    /// keys in Redis (<c>{Name}:session:…</c>, <c>{Name}:data-protection:keys</c>) — every instance of this BFF, and
    /// only they, share them.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>The name of the session cookie, which carries the session's secret.</summary>
    public required string SessionCookieName { get; init; }

    /// <summary>
    /// Whether every session must hold the platform's admin scope: the BFF then asks the identity provider for it at
    /// sign-in, and a session without it is answered 403 everywhere a session is required.
    /// </summary>
    public bool RequiresAdmin { get; init; }
}
