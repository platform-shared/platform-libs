using System.Security.Claims;
using Microsoft.AspNetCore.Http;

namespace Platform.Shared.Security;

/// <summary>
/// The caller of the current request, read from its claims: <see cref="IUserContext"/>, and the audit's
/// <see cref="ICurrentUserProvider"/>.
/// </summary>
public sealed class UserContext : IUserContext, ICurrentUserProvider
{
    private readonly IHttpContextAccessor _httpContextAccessor;

    /// <summary>The context of the request <paramref name="httpContextAccessor"/> holds at each read.</summary>
    public UserContext(IHttpContextAccessor httpContextAccessor)
    {
        _httpContextAccessor = httpContextAccessor;
    }

    private ClaimsPrincipal? User => _httpContextAccessor.HttpContext?.User;

    /// <inheritdoc/>
    public bool IsAuthenticated => User?.Identity?.IsAuthenticated ?? false;

    /// <inheritdoc/>
    public string? UserId => TokenSubject.Of(User);

    /// <summary>The error code of a caller refused by <see cref="RequireUserId"/> — the platform's code of a 401.</summary>
    public const string UnauthenticatedErrorCode = PlatformErrorCodes.Unauthorized;

    /// <inheritdoc/>
    public Guid RequireUserId() =>
        Guid.TryParse(UserId, out var id) && id != Guid.Empty
            ? id
            : throw new DomainException(
                UnauthenticatedErrorCode, "The caller's token names no account.", kind: DomainErrorKind.Unauthorized);

    /// <inheritdoc/>
    public string? UserName =>
        User?.FindFirstValue(ClaimTypes.Name) ?? User?.FindFirstValue("name");

    string? ICurrentUserProvider.CurrentUserId => UserId;

    /// <inheritdoc/>
    public bool HasScope(string scope) => User?.HasScope(scope) == true;

    /// <inheritdoc/>
    public bool HasRole(string role)
    {
        return User?.IsInRole(role) ?? false;
    }
}
