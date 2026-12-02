using System.Security.Claims;
using Microsoft.AspNetCore.Http;

namespace Platform.Shared.Security;

/// <summary>
/// The caller of the current request, read from its claims: <see cref="IUserContext"/>, and the audit's
/// <see cref="Platform.Shared.Kernel.Abstractions.ICurrentUserProvider"/>.
/// </summary>
public sealed class UserContext : IUserContext, Platform.Shared.Kernel.Abstractions.ICurrentUserProvider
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

    // A token's subject comes under one of two names: a handler that maps inbound claims (JwtSecurityTokenHandler's
    // default map) renames "sub" to ClaimTypes.NameIdentifier; one that does not (OpenIddict's own local validation, a
    // JsonWebTokenHandler with the mapping off) keeps "sub". Both are read, or such a caller would have no id.
    /// <inheritdoc/>
    public string? UserId =>
        User?.FindFirstValue(ClaimTypes.NameIdentifier) ?? User?.FindFirstValue("sub");

    /// <summary>The error code of a caller refused by <see cref="RequireUserId"/> — the platform's code of a 401.</summary>
    public const string UnauthenticatedErrorCode = "General.Unauthorized";

    /// <inheritdoc/>
    public Guid RequireUserId() =>
        Guid.TryParse(UserId, out var id) && id != Guid.Empty
            ? id
            : throw new DomainException(
                UnauthenticatedErrorCode, "The caller's token names no account.", kind: DomainErrorKind.Unauthorized);

    /// <inheritdoc/>
    public string? UserName =>
        User?.FindFirstValue(ClaimTypes.Name) ?? User?.FindFirstValue("name");

    string? Platform.Shared.Kernel.Abstractions.ICurrentUserProvider.CurrentUserId => UserId;

    /// <inheritdoc/>
    public bool HasScope(string scope) => User?.HasScope(scope) == true;

    /// <inheritdoc/>
    public bool HasRole(string role)
    {
        return User?.IsInRole(role) ?? false;
    }
}
