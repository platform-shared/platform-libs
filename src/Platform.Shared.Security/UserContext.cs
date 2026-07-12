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

        public string? UserId => User?.FindFirstValue(ClaimTypes.NameIdentifier);

        public string? UserName => User?.FindFirstValue(ClaimTypes.Name);

        string? Platform.Shared.Kernel.Abstractions.ICurrentUserProvider.CurrentUserId => UserId;

    public bool HasScope(string scope)
    {
        var scopeClaim = User?.FindFirst("scope")?.Value;
        if (string.IsNullOrEmpty(scopeClaim)) return false;
        return scopeClaim.Split(' ').Contains(scope);
    }

    public bool HasRole(string role)
    {
        return User?.IsInRole(role) ?? false;
    }
}