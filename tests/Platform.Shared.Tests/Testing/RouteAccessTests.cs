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
public sealed class RouteAccessTests
{
    private const string Policy = "sample.policy";

    [Test]
    public async Task EveryRoute_ShouldBeListedByMethod_WithTheAccessItDeclares()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddAuthorizationBuilder().AddPolicy(Policy, policy => policy.RequireAuthenticatedUser());
        await using var app = builder.Build();
        app.MapGet("/open", () => Results.Ok()).AllowAnonymous();
        app.MapGet("/plain", () => Results.Ok());
        app.MapMethods("/plain", ["PUT", "DELETE"], () => Results.Ok()).RequireAuthorization();
        app.MapGroup("/orders").RequireAuthorization(Policy).MapPost("/{id:guid}/ship", () => Results.Ok());
        app.Map("/any", () => Results.Ok());
        await app.StartAsync();

        var routes = RouteAccess.Of(app.Services);

        routes.Should().BeEquivalentTo(
            new RouteAccessEntry[]
            {
                new("* /any", false, []),
                new("DELETE /plain", false, []),
                new("GET /open", true, []),
                new("GET /plain", false, []),
                new("POST /orders/{id:guid}/ship", false, [Policy]),
                new("PUT /plain", false, [])
            },
            options => options.WithStrictOrdering());
    }
}
