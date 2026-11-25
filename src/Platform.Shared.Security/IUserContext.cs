namespace Platform.Shared.Security;

/// <summary>
/// Provides the current authenticated user's identity and permission checks.
/// </summary>
public interface IUserContext
{
    bool IsAuthenticated { get; }
    string? UserId { get; }

    /// <summary>
    /// The signed-in caller's account id — the token's subject. A token whose subject is missing or is no account id
    /// is refused as unauthenticated: a <see cref="Platform.Shared.Kernel.Primitives.DomainException"/> of kind
    /// <see cref="Platform.Shared.Kernel.Primitives.DomainErrorKind.Unauthorized"/>, which the platform answers with a
    /// 401 and its body.
    /// </summary>
    Guid RequireUserId();

    string? UserName { get; }
    bool HasScope(string scope);
    bool HasRole(string role);
}
