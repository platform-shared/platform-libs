using System.Net;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using NUnit.Framework;
using Platform.Shared.Testing;

namespace Platform.Shared.Tests.Testing;

[TestFixture]
public sealed class TestRemoteAddressTests
{
    [Test]
    public async Task EveryRequest_ShouldComeFromTheAddress()
    {
        var edge = IPAddress.Parse("10.0.0.5");
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddPlatformTestRemoteAddress(edge);
        await using var app = builder.Build();
        app.MapGet("/from", (HttpContext http) => http.Connection.RemoteIpAddress!.ToString());
        await app.StartAsync();

        var from = await app.GetTestClient().GetStringAsync("/from");

        from.Should().Be(edge.ToString());
    }
}
