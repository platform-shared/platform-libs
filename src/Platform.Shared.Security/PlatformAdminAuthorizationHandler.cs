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
        // OpenIddict normalizes the JWT "scope" claim into one claim per scope, so
        // FindFirst("scope") would only return the first scope. Check all of them.
        var hasScope = context.User?.FindAll("scope")
            .Any(c => c.Value.Split(' ').Contains(PlatformAdminRequirement.RequiredScope)) == true;

        if (hasScope)
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}
