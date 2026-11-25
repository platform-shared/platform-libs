using System.Net;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using NUnit.Framework;
using Platform.Shared.Security;
using Platform.Shared.Testing;

namespace Platform.Shared.Tests.Security;

/// <summary>
/// A service's every route requires a signed-in caller unless it says otherwise: a route opens to anyone only by
/// allowing anonymous callers, so a route that forgets to declare its access is closed, not open. The registration is
/// the one the services make (the JWT services through <c>AddPlatformSecurity</c>, the identity provider through
/// <c>AddPlatformAuthorization</c>, which it calls); the test host signs in by header.
/// </summary>
[TestFixture]
public sealed class DefaultAccessTests
{
    private WebApplication _app = null!;

    [OneTimeSetUp]
    public async Task OneTimeSetUp()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Auth:Authority"] = "http://localhost:5100",
            ["Auth:Audience"] = "platform"
        });
        builder.Services.AddPlatformSecurity(builder.Configuration);
        builder.Services.AddPlatformTestAuthentication();

        _app = builder.Build();
        _app.UseAuthentication();
        _app.UseAuthorization();
        _app.MapGet("/declares-nothing", () => Results.Ok());
        _app.MapGet("/open", () => Results.Ok()).AllowAnonymous();
        await _app.StartAsync();
    }

    [OneTimeTearDown]
    public async Task OneTimeTearDown() => await _app.DisposeAsync();

    [Test]
    public async Task ARouteThatDeclaresNothing_ShouldRefuseACallerWhoIsNotSignedIn()
    {
        var response = await _app.GetTestClient().GetAsync("/declares-nothing");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Test]
    public async Task ARouteThatDeclaresNothing_ShouldServeASignedInCaller()
    {
        var response = await _app.GetTestClient().SignedInAs(Guid.CreateVersion7()).GetAsync("/declares-nothing");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Test]
    public async Task ARouteThatAllowsAnonymousCallers_ShouldServeAnyone()
    {
        var response = await _app.GetTestClient().GetAsync("/open");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }
}
