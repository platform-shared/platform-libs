namespace Platform.Shared.Security;

/// <summary>
/// How a service validates the access tokens it receives (the <c>Auth</c> section): the identity provider that issues
/// them and the audience they must name. A missing or relative authority, an authority over plain http while HTTPS
/// metadata is required, or a missing audience stops the start — instead of failing every request.
/// </summary>
public sealed class PlatformAuthOptions
{
    /// <summary>The configuration section the token validation settings are read from.</summary>
    public const string SectionName = "Auth";

    /// <summary>The identity provider's address (its OpenID Connect discovery document lives under it).</summary>
    public string Authority { get; set; } = string.Empty;

    /// <summary>The audience every accepted token must name.</summary>
    public string Audience { get; set; } = string.Empty;

    /// <summary>Whether the authority must be reached over HTTPS; false only for a local identity provider over http.</summary>
    public bool RequireHttpsMetadata { get; set; } = true;
}
