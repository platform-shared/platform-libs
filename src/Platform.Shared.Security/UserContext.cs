using System.Security.Claims;
using Microsoft.AspNetCore.Http;

namespace Platform.Shared.Security;

/// <summary>
/// Default implementation of IUserContext. Reads claims from the current HttpContext.
/// Also implements ICurrentUserProvider for infrastructure audit interceptor.
/// </summary>
public sealed class UserContext : IUserContext, Platform.Shared.Kernel.Abstractions.ICurrentUserProvider
{
    private readonly IHttpContextAccessor _httpContextAccessor;

    public UserContext(IHttpContextAccessor httpContextAccessor)
    {
        _httpContextAccessor = httpContextAccessor;
    }

    private ClaimsPrincipal? User => _httpContextAccessor.HttpContext?.User;

    public bool IsAuthenticated => User?.Identity?.IsAuthenticated ?? false;

    // Claim type resolution must be robust to BOTH claim-naming conventions seen
    // across the platform:
    //   - Legacy ClaimTypes URIs, produced when a token handler remaps inbound JWT
    //     claims (e.g. JwtSecurityTokenHandler's default inbound claim type map).
    //   - Raw OAuth/OIDC short claim names ("sub", "name"), produced by OpenIddict's
    //     own local token validation (UseLocalServer, used by an identity provider to
    //     validate its own tokens) and by modern JsonWebTokenHandler configurations
    //     that disable inbound claim mapping. Neither of these remaps "sub" to
    //     ClaimTypes.NameIdentifier, so relying on the legacy URI alone silently
    //     breaks IUserContext for any such caller.
    public string? UserId =>
        User?.FindFirstValue(ClaimTypes.NameIdentifier) ?? User?.FindFirstValue("sub");

    public string? UserName =>
        User?.FindFirstValue(ClaimTypes.Name) ?? User?.FindFirstValue("name");

    string? Platform.Shared.Kernel.Abstractions.ICurrentUserProvider.CurrentUserId => UserId;

    public bool HasScope(string scope)
    {
        // OpenIddict normalizes the JWT "scope" claim into one claim per scope, so
        // FindFirst("scope") would only return the first scope. Check all of them.
        return User?.FindAll("scope")
            .Any(c => c.Value.Split(' ').Contains(scope)) == true;
    }

    public bool HasRole(string role)
    {
        return User?.IsInRole(role) ?? false;
    }
}
