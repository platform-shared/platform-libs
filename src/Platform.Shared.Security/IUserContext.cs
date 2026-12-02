namespace Platform.Shared.Security;

/// <summary>
/// The caller of the current request, as its token names it; a route reads its caller with <see cref="RequireUserId"/>.
/// </summary>
public interface IUserContext
{
    /// <summary>Whether a caller signed in — a token was accepted.</summary>
    bool IsAuthenticated { get; }

    /// <summary>
    /// The token's subject as it came (<c>sub</c>, or the name identifier claim), not checked to be an account id — null
    /// for an anonymous caller or a token naming none. A route reads its caller with <see cref="RequireUserId"/>.
    /// </summary>
    string? UserId { get; }

    /// <summary>
    /// The signed-in caller's account id — the token's subject. A token whose subject is missing or is no account id
    /// is refused as unauthenticated: a <see cref="Platform.Shared.Kernel.Primitives.DomainException"/> of kind
    /// <see cref="Platform.Shared.Kernel.Primitives.DomainErrorKind.Unauthorized"/>, which the platform answers with a
    /// 401 and its body.
    /// </summary>
    Guid RequireUserId();

    /// <summary>The token's name claim as it came; null for an anonymous caller or a token naming none.</summary>
    string? UserName { get; }

    /// <summary>
    /// Whether the token grants <paramref name="scope"/>, read as <see cref="ClaimsPrincipalScopeExtensions.HasScope"/>
    /// reads it; false for an anonymous caller.
    /// </summary>
    bool HasScope(string scope);

    /// <summary>Whether the token names the role <paramref name="role"/>; false for an anonymous caller.</summary>
    bool HasRole(string role);
}
