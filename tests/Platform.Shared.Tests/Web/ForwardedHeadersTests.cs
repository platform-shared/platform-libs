using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using NUnit.Framework;
using Platform.Shared.Testing;
using Platform.Shared.Web;

namespace Platform.Shared.Tests.Web;

/// <summary>
/// Behind the edge proxy a service sees the client's address and scheme (<c>X-Forwarded-For</c> /
/// <c>X-Forwarded-Proto</c>) only when the connection comes from a proxy the configuration trusts — by address or
/// by network. With none configured the headers are ignored, so a client cannot claim another address.
/// </summary>
[TestFixture]
public class ForwardedHeadersTests
{
    [Test]
    public async Task FromATrustedProxy_ShouldSeeTheClientsAddressAndScheme()
    {
        await using var app = await StartAsync(("ForwardedHeaders:KnownProxies:0", "127.0.0.1"));

        (await WhoIsCallingAsync(app)).Should().Be("https 203.0.113.7");
    }

    [Test]
    public async Task FromATrustedNetwork_ShouldSeeTheClientsAddressAndScheme()
    {
        await using var app = await StartAsync(("ForwardedHeaders:KnownNetworks:0", "127.0.0.0/8"));

        (await WhoIsCallingAsync(app)).Should().Be("https 203.0.113.7");
    }

    [Test]
    public async Task WithNoTrustedProxy_ShouldIgnoreTheHeaders()
    {
        await using var app = await StartAsync();

        (await WhoIsCallingAsync(app)).Should().Be("http 127.0.0.1", "a caller cannot claim another address");
    }

    private static async Task<WebApplication> StartAsync(params (string Key, string Value)[] settings)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.AddPlatformTestLogging();
        builder.Configuration.AddInMemoryCollection(settings.Select(s => new KeyValuePair<string, string?>(s.Key, s.Value)));
        builder.Services.AddPlatformWeb();

        var app = builder.Build();
        app.UsePlatformWeb();
        app.MapGet("/caller", (HttpContext http) => $"{http.Request.Scheme} {http.Connection.RemoteIpAddress}");
        await app.StartAsync();
        return app;
    }

    /// <summary>A request as the proxy forwards it, for client 203.0.113.7 over HTTPS; the answer is what the service saw.</summary>
    private static async Task<string> WhoIsCallingAsync(WebApplication app)
    {
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
        using var request = new HttpRequestMessage(HttpMethod.Get, "/caller");
        request.Headers.Add("X-Forwarded-For", "203.0.113.7");
        request.Headers.Add("X-Forwarded-Proto", "https");
        using var response = await client.SendAsync(request);
        return await response.Content.ReadAsStringAsync();
    }
}
