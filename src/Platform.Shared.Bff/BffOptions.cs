namespace Platform.Shared.Bff;

/// <summary>
/// The settings of a backend-for-frontend's sign-in and session, the <c>Bff</c> section — checked at start by
/// <see cref="BffOptionsValidator"/>. The application keeps its own settings in the same section (the addresses of
/// what it proxies to); each reads its own keys.
/// </summary>
public sealed class BffOptions
{
    /// <summary>The configuration section: <c>Bff</c>.</summary>
    public const string SectionName = "Bff";

    /// <summary>The identity provider's public address (its issuer).</summary>
    public required string Authority { get; init; }

    /// <summary>The BFF's client at the identity provider — the client the provider registered for this application.</summary>
    public required string ClientId { get; init; }

    /// <summary>That client's secret — a secret of the deployment's environment, the very value the provider holds.</summary>
    public required string ClientSecret { get; init; }

    /// <summary>The BFF's own public address the identity provider sends the browser back to (<c>…/signin-oidc</c>).</summary>
    public required string RedirectUri { get; init; }

    /// <summary>
    /// The BFF's own public address the identity provider sends the browser back to once it has ended the sign-in
    /// (<c>…/signout-callback-oidc</c>).
    /// </summary>
    public required string PostLogoutRedirectUri { get; init; }

    /// <summary>
    /// How long an idle session lives in Redis; each request of the person renews it — not one the app marks as its own
    /// background request (<see cref="BffRequests.BackgroundHeader"/>), nor a hub's connection.
    /// </summary>
    public TimeSpan SessionSlidingExpiration { get; init; } = TimeSpan.FromHours(1);

    /// <summary>
    /// The most a session lives from its sign-in, however it is used; null — no cap. With a cap, a proxied connection (a
    /// hub's) also ends once its session is gone, checked every <see cref="SessionCheckInterval"/>.
    /// </summary>
    public TimeSpan? SessionAbsoluteExpiration { get; init; }

    /// <summary>How often a proxied connection of an application with a session cap checks that its session lives.</summary>
    public TimeSpan SessionCheckInterval { get; init; } = TimeSpan.FromMinutes(1);

    /// <summary>The access token is refreshed when it expires within this window.</summary>
    public TimeSpan RefreshWindow { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Whether the BFF's public address, <see cref="RedirectUri"/>, is https: its cookies are then <c>Secure</c> and its
    /// sign-in takes only https requests. A local address over plain http (a local stack) lifts both.
    /// </summary>
    public bool IsPublicAddressHttps =>
        Uri.TryCreate(RedirectUri, UriKind.Absolute, out var address) && address.Scheme == Uri.UriSchemeHttps;
}
