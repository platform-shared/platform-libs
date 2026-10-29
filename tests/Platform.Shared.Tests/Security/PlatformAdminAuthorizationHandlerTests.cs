using System.Security.Claims;
using FluentAssertions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Platform.Shared.Security;

namespace Platform.Shared.Tests.Security;

/// <summary>
/// Unit tests for the central admin authorization handler. Guards the rule that ALL
/// "scope" claims are checked (not just the first) and both space-delimited and
/// per-scope claim shapes are accepted.
/// </summary>
[TestFixture]
public class PlatformAdminAuthorizationHandlerTests
{
    private static async Task<bool> EvaluateAsync(ClaimsPrincipal user)
    {
        var requirement = new PlatformAdminRequirement();
        var context = new AuthorizationHandlerContext([requirement], user, resource: null);
        await new PlatformAdminAuthorizationHandler().HandleAsync(context);
        return context.HasSucceeded;
    }

    private static ClaimsPrincipal UserWithScopes(params string[] scopeClaims) =>
        new(new ClaimsIdentity(scopeClaims.Select(s => new Claim("scope", s)), "Test"));

    [Test]
    public async Task SpaceDelimitedScope_ContainingAdmin_Succeeds()
    {
        var granted = await EvaluateAsync(UserWithScopes("openid profile platform.admin"));
        granted.Should().BeTrue();
    }

    [Test]
    public async Task MultipleScopeClaims_OneIsAdmin_Succeeds()
    {
        // Regression guard: OpenIddict may emit one claim per scope — the handler must
        // scan all "scope" claims, not just the first.
        var granted = await EvaluateAsync(UserWithScopes("openid", "profile", "platform.admin"));
        granted.Should().BeTrue();
    }

    [Test]
    public async Task WithoutAdminScope_DoesNotSucceed()
    {
        var granted = await EvaluateAsync(UserWithScopes("openid profile"));
        granted.Should().BeFalse();
    }

    [Test]
    public async Task NoScopeClaims_DoesNotSucceed()
    {
        var granted = await EvaluateAsync(new ClaimsPrincipal(new ClaimsIdentity()));
        granted.Should().BeFalse();
    }

    [Test]
    public async Task AdminPolicy_ShouldBeRegisteredUnderItsName_AndRequireTheAdminScope()
    {
        var authorization = new ServiceCollection().AddLogging().AddPlatformAuthorization()
            .BuildServiceProvider().GetRequiredService<IAuthorizationService>();

        (await authorization.AuthorizeAsync(UserWithScopes("openid platform.admin"), PlatformPolicies.Admin)).Succeeded.Should().BeTrue();
        (await authorization.AuthorizeAsync(UserWithScopes("openid"), PlatformPolicies.Admin)).Succeeded.Should().BeFalse();
    }
}
