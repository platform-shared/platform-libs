namespace Platform.Shared.Security;

/// <summary>
/// Provides the current authenticated user's identity and permission checks.
/// </summary>
public interface IUserContext
{
    bool IsAuthenticated { get; }
    string? UserId { get; }
    string? UserName { get; }
    bool HasScope(string scope);
    bool HasRole(string role);
}
