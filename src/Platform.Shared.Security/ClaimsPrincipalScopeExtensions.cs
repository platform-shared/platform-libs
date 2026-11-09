using System.Security.Claims;

namespace Platform.Shared.Security;

/// <summary>
/// The one reading of a token's scopes. A token carries them as one space-delimited <c>scope</c> claim or, as OpenIddict
/// normalizes it, as one claim per scope, so every claim is read and each is split.
/// </summary>
public static class ClaimsPrincipalScopeExtensions
{
    private const string ScopeClaim = "scope";

    /// <summary>Whether the principal holds <paramref name="scope"/>, by its whole name.</summary>
    public static bool HasScope(this ClaimsPrincipal principal, string scope)
        => principal.FindAll(ScopeClaim).Any(claim => claim.Value.Split(' ').Contains(scope));
}
