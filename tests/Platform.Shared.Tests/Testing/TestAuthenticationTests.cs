using System.Net;
using System.Security.Claims;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Platform.Shared.Testing;

namespace Platform.Shared.Tests.Testing;

[TestFixture]
public sealed class TestAuthenticationTests
{
    private WebApplication _app = null!;

    [OneTimeSetUp]
    public async Task OneTimeSetUp()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddAuthorization();
        builder.Services.AddPlatformTestAuthentication();

        _app = builder.Build();
        _app.UseAuthentication();
        _app.UseAuthorization();
        _app.MapGet("/me", (ClaimsPrincipal user) => $"{user.FindFirstValue("sub")}|{user.FindFirstValue("scope")}")
            .RequireAuthorization();
        await _app.StartAsync();
    }

    [OneTimeTearDown]
    public async Task OneTimeTearDown() => await _app.DisposeAsync();

    [Test]
    public async Task AClientSignedInAsNobody_ShouldBeUnauthorized()
    {
        var response = await _app.GetTestClient().GetAsync("/me");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Test]
    public async Task TheRequest_ShouldBeTheNamedUsers_WithTheirScopes()
    {
        var userId = Guid.CreateVersion7();

        var body = await _app.GetTestClient().SignedInAs(userId, "openid platform.admin").GetStringAsync("/me");

        body.Should().Be($"{userId}|openid platform.admin");
    }

    [Test]
    public async Task TheRequest_WithoutScopes_ShouldCarryNone()
    {
        var userId = Guid.CreateVersion7();

        var body = await _app.GetTestClient().SignedInAs(userId).GetStringAsync("/me");

        body.Should().Be($"{userId}|");
    }
}
