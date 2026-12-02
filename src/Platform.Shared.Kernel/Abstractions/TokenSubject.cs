using System.Security.Claims;

namespace Platform.Shared.Kernel.Abstractions;

/// <summary>
/// The one reading of a caller's account id — the subject of the token it signed in with — wherever the platform needs
/// it: the caller's context, the log lines' <c>UserId</c>, a limit kept per account, a BFF's sign-in.
/// </summary>
public static class TokenSubject
{
    /// <summary>The subject's claim as a token names it: <c>sub</c>.</summary>
    public const string ClaimType = "sub";

    /// <summary>
    /// The subject of <paramref name="principal"/>, as it came; null without a principal or a subject. A token handler
    /// that maps inbound claims (the default map of <c>JwtSecurityTokenHandler</c>) renames <c>sub</c> to
    /// <see cref="ClaimTypes.NameIdentifier"/>; one that does not (OpenIddict's own validation, a
    /// <c>JsonWebTokenHandler</c> with the mapping off) keeps <c>sub</c> — both are read, or such a caller would have no id.
    /// </summary>
    public static string? Of(ClaimsPrincipal? principal) =>
        principal?.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? principal?.FindFirst(ClaimType)?.Value;
}
