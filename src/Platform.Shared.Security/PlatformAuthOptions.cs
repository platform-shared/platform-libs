namespace Platform.Shared.Security;

/// <summary>
/// How a service validates the access tokens it receives (the <c>Auth</c> section): the identity provider that issues
/// them and the audience they must name. A missing or relative authority, an authority over plain http that is not local,
/// or a missing audience stops the start — instead of failing every request.
/// </summary>
public sealed class PlatformAuthOptions
{
    /// <summary>The configuration section the token validation settings are read from.</summary>
    public const string SectionName = "Auth";

    /// <summary>
    /// The identity provider's address (its OpenID Connect discovery document lives under it): https, or http only when it
    /// is local (<c>Platform.Shared.Kernel.Hosting.PublicAddress</c>). Its scheme decides whether the provider's metadata
    /// must be fetched over https.
    /// </summary>
    public string Authority { get; set; } = string.Empty;

    /// <summary>The audience every accepted token must name.</summary>
    public string Audience { get; set; } = string.Empty;
}
