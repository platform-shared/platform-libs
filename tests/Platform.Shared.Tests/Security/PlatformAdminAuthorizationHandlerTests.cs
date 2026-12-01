using System.Security.Claims;
using FluentAssertions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using NUnit.Framework;
using Platform.Shared.Security;

namespace Platform.Shared.Tests.Security;

/// <summary>
/// Unit tests for the central admin authorization handler. Guards the rule that ALL
/// "scope" claims are checked (not just the first) and both space-delimited and
/// per-scope claim shapes are accepted; a signed-in caller refused an admin route leaves a Warning naming it.
/// </summary>
[TestFixture]
public class PlatformAdminAuthorizationHandlerTests
{
    private const string AdminRoute = "/admin/accounts";

    private static async Task<(bool Granted, IReadOnlyList<FakeLogRecord> Lines)> EvaluateAsync(ClaimsPrincipal user)
    {
        var requirement = new PlatformAdminRequirement();
        var http = new DefaultHttpContext();
        http.Request.Path = AdminRoute;
        var context = new AuthorizationHandlerContext([requirement], user, resource: http);
        var logger = new FakeLogger<PlatformAdminAuthorizationHandler>();
        await new PlatformAdminAuthorizationHandler(logger).HandleAsync(context);
        return (context.HasSucceeded, logger.Collector.GetSnapshot());
    }

    private static ClaimsPrincipal UserWithScopes(params string[] scopeClaims) =>
        new(new ClaimsIdentity(scopeClaims.Select(s => new Claim("scope", s)), "Test"));

    [Test]
    public async Task SpaceDelimitedScope_ContainingAdmin_Succeeds()
    {
        var (granted, lines) = await EvaluateAsync(UserWithScopes("openid profile platform.admin"));
        granted.Should().BeTrue();
        lines.Should().BeEmpty();
    }

    [Test]
    public async Task MultipleScopeClaims_OneIsAdmin_Succeeds()
    {
        // Regression guard: OpenIddict may emit one claim per scope — the handler must
        // scan all "scope" claims, not just the first.
        var (granted, _) = await EvaluateAsync(UserWithScopes("openid", "profile", "platform.admin"));
        granted.Should().BeTrue();
    }

    [Test]
    public async Task WithoutAdminScope_DoesNotSucceed_AndWritesAWarningNamingTheRoute()
    {
        var (granted, lines) = await EvaluateAsync(UserWithScopes("openid profile"));

        granted.Should().BeFalse();
        lines.Should().ContainSingle(line => line.Level == LogLevel.Warning && line.Message.Contains(AdminRoute),
            "a signed-in caller refused an admin route is a security milestone");
    }

    [Test]
    public async Task AnAnonymousCaller_DoesNotSucceed_AndWritesNothing()
    {
        var (granted, lines) = await EvaluateAsync(new ClaimsPrincipal(new ClaimsIdentity()));

        granted.Should().BeFalse();
        lines.Should().BeEmpty("nobody signed in — its 401 says so, and no admin was refused");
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
