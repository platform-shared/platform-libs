using System.Security.Claims;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using NUnit.Framework;
using Platform.Shared.Security;

namespace Platform.Shared.Tests.Security;

/// <summary>
/// The one reading of a token's scopes: both shapes a token may carry them in, and only a scope's whole name.
/// </summary>
[TestFixture]
public class ScopeClaimsTests
{
    private static ClaimsPrincipal WithScopeClaims(params string[] values) =>
        new(new ClaimsIdentity(values.Select(value => new Claim("scope", value)), "Test"));

    [Test]
    public void OneSpaceDelimitedClaim_ShouldBeRead() =>
        WithScopeClaims("openid profile platform.admin").HasScope("platform.admin").Should().BeTrue();

    [Test]
    public void OneClaimPerScope_ShouldEachBeRead() =>
        WithScopeClaims("openid", "profile", "platform.admin").HasScope("platform.admin").Should().BeTrue();

    [Test]
    public void APartOfAScopesName_ShouldNotMatch() =>
        WithScopeClaims("platform.administrator").HasScope("platform.admin").Should().BeFalse();

    [Test]
    public void NoScopeClaims_ShouldNotMatch() =>
        new ClaimsPrincipal(new ClaimsIdentity()).HasScope("platform.admin").Should().BeFalse();

    [Test]
    public void UserContext_ShouldReadEveryScopeClaim()
    {
        var accessor = new HttpContextAccessor
        {
            HttpContext = new DefaultHttpContext { User = WithScopeClaims("openid", "platform.admin") }
        };

        new UserContext(accessor).HasScope("platform.admin").Should().BeTrue();
    }

    [Test]
    public void UserContext_WithoutARequest_ShouldHoldNoScope() =>
        new UserContext(new HttpContextAccessor()).HasScope("platform.admin").Should().BeFalse();
}
