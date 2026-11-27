using System.Buffers.Text;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Platform.Shared.Bff;
using Platform.Shared.Testing;
using Platform.Shared.Web;
using Yarp.ReverseProxy.Configuration;

namespace Platform.Shared.IntegrationTests.Bff;

/// <summary>
/// A BFF made of the platform's package alone, on a real port, with the run's Redis, the identity provider's stand-in as
/// its authority and one proxied service that answers with the Authorization header it received.
/// </summary>
internal sealed class BffTestHost : IAsyncDisposable
{
    public static readonly BffApplication Application = new()
    {
        Name = "bff-tests",
        SessionCookieName = "bff-tests.session"
    };

    private readonly WebApplication _bff;
    private readonly WebApplication _service;

    private BffTestHost(WebApplication bff, WebApplication service, FakeIdentityServer identity, Uri address)
    {
        _bff = bff;
        _service = service;
        Identity = identity;
        Address = address;
    }

    public FakeIdentityServer Identity { get; }

    public Uri Address { get; }

    public IServiceProvider Services => _bff.Services;

    public static async Task<BffTestHost> StartAsync()
    {
        var identity = await FakeIdentityServer.StartAsync();
        var service = await StartEchoServiceAsync();
        var address = new Uri($"http://127.0.0.1:{FreePort()}/");

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls(address.AbsoluteUri);
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:redis"] = IntegrationTestFixture.RedisConnectionString,
            ["Bff:Authority"] = identity.BaseAddress.AbsoluteUri,
            ["Bff:ClientId"] = "bff-tests",
            ["Bff:ClientSecret"] = "bff-tests-secret",
            ["Bff:RedirectUri"] = new Uri(address, "signin-oidc").AbsoluteUri,
            ["Platform:Version"] = "test"
        });

        builder.Services.AddPlatformJson();
        builder.Services.AddPlatformWeb();
        builder.Services.AddPlatformBff(builder.Configuration, Application).LoadFromMemory(
            [new RouteConfig { RouteId = "api", ClusterId = "service", Match = new RouteMatch { Path = "/api/{**rest}" } }],
            [new ClusterConfig
            {
                ClusterId = "service",
                Destinations = new Dictionary<string, DestinationConfig>
                {
                    ["service"] = new() { Address = service.Urls.Single() }
                }
            }]);

        var bff = builder.Build();
        bff.UsePlatformWeb();
        bff.UsePlatformBff();
        bff.MapPlatformBffSignIn();
        bff.MapPlatformBffProxy();
        await bff.StartAsync();

        return new BffTestHost(bff, service, identity, address);
    }

    /// <summary>A browser of this BFF.</summary>
    public BffBrowser Browser() => new(Address);

    /// <summary>The whole sign-in flow; the callback's answer, whose session cookie the browser now holds.</summary>
    public static async Task<HttpResponseMessage> SignInAsync(BffBrowser browser)
    {
        using var identityPage = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false });

        var login = await browser.Client.GetAsync(new Uri("login", UriKind.Relative));
        login.StatusCode.Should().Be(HttpStatusCode.Redirect, await login.Content.ReadAsStringAsync());
        var authorized = await identityPage.GetAsync(login.Headers.Location);
        return await browser.Client.GetAsync(authorized.Headers.Location);
    }

    /// <summary>The session the browser's cookie opens, or null.</summary>
    public async Task<BffSession?> SessionOfAsync(BffBrowser browser)
    {
        var secret = browser.SessionSecret;
        if (secret is null)
        {
            return null;
        }

        using var scope = Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ISessionStore>().GetAsync(SessionSecret.StoreKeyOf(secret));
    }

    /// <summary>An access token that is a JWT expiring at <paramref name="expiresAt"/>, unsigned: the BFF reads it, never validates it.</summary>
    public static string AccessTokenExpiringAt(DateTimeOffset expiresAt) =>
        $"{Encode(new { alg = "none", typ = "JWT" })}.{Encode(new { sub = "fake-subject", exp = expiresAt.ToUnixTimeSeconds() })}.";

    public async ValueTask DisposeAsync()
    {
        await _bff.DisposeAsync();
        await _service.DisposeAsync();
        await Identity.DisposeAsync();
    }

    private static async Task<WebApplication> StartEchoServiceAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var service = builder.Build();
        service.MapGet("/api/{**rest}", (HttpRequest request) => request.Headers.Authorization.ToString());
        await service.StartAsync();
        return service;
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static string Encode<T>(T value) => Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(value));
}
