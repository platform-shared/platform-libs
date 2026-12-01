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

    /// <summary>
    /// Whether every sign-in asks the identity provider for a sign-in made anew (<c>prompt=login</c>) — the person's own
    /// step, never a sign-in the provider already holds — and refuses one whose identity token says it was made before
    /// the sign-in started (<c>auth_time</c>), which the provider's client does not check by itself.
    /// </summary>
    public bool SignsInAnewEachTime { get; init; }
}
