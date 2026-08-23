using Microsoft.AspNetCore.Authorization;

namespace Platform.Shared.Security;

/// <summary>
/// Requirement for the platform.admin scope — used for admin-only endpoints.
/// </summary>
public sealed class PlatformAdminRequirement : IAuthorizationRequirement
{
    public const string RequiredScope = "platform.admin";
}

/// <summary>
/// Handler that checks for the platform.admin scope in the JWT scope claim.
/// </summary>
public sealed class PlatformAdminAuthorizationHandler : AuthorizationHandler<PlatformAdminRequirement>
{
    /// <summary>
    /// Succeeds if the JWT scope claim contains "platform.admin".
    /// </summary>
    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        PlatformAdminRequirement requirement)
    {
        var scopeClaim = context.User?.FindFirst("scope")?.Value;
        if (!string.IsNullOrEmpty(scopeClaim) &&
            scopeClaim.Split(' ').Contains(PlatformAdminRequirement.RequiredScope))
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}
