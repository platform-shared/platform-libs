using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Platform.Shared.Security;

/// <summary>An admin's requirement — the token grants <see cref="RequiredScope"/>; <c>PlatformPolicies.Admin</c> holds it.</summary>
public sealed class PlatformAdminRequirement : IAuthorizationRequirement
{
    /// <summary>The scope an admin's token carries.</summary>
    public const string RequiredScope = "platform.admin";
}

/// <summary>
/// Handler that checks for the platform.admin scope in the JWT scope claim. A signed-in caller without it is refused the
/// route (403) — a security milestone, written as a Warning naming the route; who asked is the request's own enrichment.
/// An anonymous caller is no such refusal (its 401 says only that nobody signed in), and writes nothing.
/// </summary>
public sealed class PlatformAdminAuthorizationHandler(ILogger<PlatformAdminAuthorizationHandler> logger)
    : AuthorizationHandler<PlatformAdminRequirement>
{
    /// <summary>
    /// Succeeds if the JWT scope claim contains "platform.admin".
    /// </summary>
    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        PlatformAdminRequirement requirement)
    {
        if (context.User.HasScope(PlatformAdminRequirement.RequiredScope))
        {
            context.Succeed(requirement);
        }
        else if (context.User.Identity?.IsAuthenticated == true)
        {
            AdminAccessLog.Refused(logger, (context.Resource as HttpContext)?.Request.Path ?? PathString.Empty);
        }

        return Task.CompletedTask;
    }
}

internal static partial class AdminAccessLog
{
    [LoggerMessage(Level = LogLevel.Warning, Message = "An admin route was refused to a caller without the admin scope: {Path}")]
    public static partial void Refused(ILogger logger, PathString path);
}
