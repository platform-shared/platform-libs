using System.Buffers.Text;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Platform.Shared.Bff;
using Platform.Shared.Kernel.Primitives;
using Platform.Shared.Testing;
using Platform.Shared.Web;
using Yarp.ReverseProxy.Configuration;

namespace Platform.Shared.IntegrationTests.Bff;

/// <summary>What sets one test BFF apart from the default one.</summary>
internal sealed record BffTestHostOptions
{
    public BffApplication Application { get; init; } = BffTestHost.Application;

    /// <summary>An identity provider's stand-in another host uses too; the host then leaves it running at its end.</summary>
    public FakeIdentityServer? Identity { get; init; }

    /// <summary>The scheme of the BFF's public address: <c>https</c> puts it behind an edge proxy that takes TLS off.</summary>
    public string PublicScheme { get; init; } = Uri.UriSchemeHttp;

    /// <summary>Settings over the default environment.</summary>
    public IReadOnlyDictionary<string, string?> Settings { get; init; } = new Dictionary<string, string?>();

    /// <summary>Registrations over the BFF's own (a clock).</summary>
    public Action<IServiceCollection>? Services { get; init; }

    /// <summary>The proxy's routes and clusters in place of the one service that echoes what it received.</summary>
    public (IReadOnlyList<RouteConfig> Routes, IReadOnlyList<ClusterConfig> Clusters)? Proxy { get; init; }
}

/// <summary>
/// A BFF made of the platform's package alone, on a real port, with the run's Redis, the identity provider's stand-in as
/// its authority and one proxied service that answers with the Authorization header it received. Its log lines are
/// collected (<c>GetFakeLogCollector</c>).
/// </summary>
internal sealed class BffTestHost : IAsyncDisposable
{
    public static readonly BffApplication Application = new()
    {
        Name = "bff-tests",
        SessionCookieName = "bff-tests.session"
    };

    /// <summary>A port nothing listens on: a dependency that cannot be reached.</summary>
    public const string ClosedAddress = "http://127.0.0.1:9/";

    /// <summary>The client the BFF is at the identity provider.</summary>
    public const string ClientId = "bff-tests";

    private const string PostLogoutPath = "signout-callback-oidc";

    /// <summary>The header an edge proxy that takes TLS off sends with every request.</summary>
    public const string ForwardedProto = "X-Forwarded-Proto";

    private readonly WebApplication _bff;
    private readonly WebApplication _service;
    private readonly bool _ownsIdentity;

    private BffTestHost(
        WebApplication bff, WebApplication service, FakeIdentityServer identity, bool ownsIdentity, Uri address,
        Uri redirectUri, BffApplication application)
    {
        _bff = bff;
        _service = service;
        _ownsIdentity = ownsIdentity;
        Identity = identity;
        Address = address;
        RedirectUri = redirectUri;
        App = application;
    }

    public FakeIdentityServer Identity { get; }

    /// <summary>Where the BFF listens: plain http on the loopback, whatever its public address.</summary>
    public Uri Address { get; }

    /// <summary>The BFF's public address of the sign-in's return.</summary>
    public Uri RedirectUri { get; }

    /// <summary>The BFF's public address the identity provider sends the browser back to once a sign-in ended.</summary>
    public Uri PostLogoutRedirectUri => new(RedirectUri, PostLogoutPath);

    public BffApplication App { get; }

    public IServiceProvider Services => _bff.Services;

    public static async Task<BffTestHost> StartAsync(BffTestHostOptions? options = null)
    {
        options ??= new BffTestHostOptions();
        var identity = options.Identity ?? await FakeIdentityServer.StartAsync();
        var service = await StartEchoServiceAsync();
        var port = FreePort();
        var address = new Uri($"http://127.0.0.1:{port}/");
        var redirectUri = new Uri($"{options.PublicScheme}://127.0.0.1:{port}/signin-oidc");

        var settings = new Dictionary<string, string?>
        {
            ["ConnectionStrings:redis"] = IntegrationTestFixture.RedisConnectionString,
            ["Bff:Authority"] = identity.BaseAddress.AbsoluteUri,
            ["Bff:ClientId"] = ClientId,
            ["Bff:ClientSecret"] = "bff-tests-secret",
            ["Bff:RedirectUri"] = redirectUri.AbsoluteUri,
            ["Bff:PostLogoutRedirectUri"] = new Uri(redirectUri, PostLogoutPath).AbsoluteUri,
            ["Platform:Version"] = "test"
        };
        if (options.PublicScheme == Uri.UriSchemeHttps)
        {
            // The test's requests come from the loopback, as an edge proxy's would.
            settings["ForwardedHeaders:KnownProxies:0"] = IPAddress.Loopback.ToString();
        }

        foreach (var (key, value) in options.Settings)
        {
            settings[key] = value;
        }

        WebApplication? bff = null;
        try
        {
            bff = Build(options, settings, address, service.Urls.Single());
            await bff.StartAsync();
        }
        catch
        {
            // A BFF its settings refuse — at registration or at start — leaves nothing running behind the test.
            if (bff is not null)
            {
                await bff.DisposeAsync();
            }

            await service.DisposeAsync();
            if (options.Identity is null)
            {
                await identity.DisposeAsync();
            }

            throw;
        }

        return new BffTestHost(bff, service, identity, options.Identity is null, address, redirectUri, options.Application);
    }

    private static WebApplication Build(
        BffTestHostOptions options, Dictionary<string, string?> settings, Uri address, string serviceAddress)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.Logging.AddFakeLogging();
        builder.WebHost.UseUrls(address.AbsoluteUri);
        builder.Configuration.AddInMemoryCollection(settings);

        builder.Services.AddPlatformJson();
        builder.Services.AddPlatformWeb();
        builder.Services.AddOpenApi(options => options.UsePlatformDocument("Sample app's BFF", "An app's backend."));
        var (routes, clusters) = options.Proxy ?? (
            [
                new RouteConfig { RouteId = "api", ClusterId = "service", Match = new RouteMatch { Path = "/api/{**rest}" } },
                new RouteConfig { RouteId = "hub", ClusterId = "service", Match = new RouteMatch { Path = "/hubs/{**rest}" } }
            ],
            [Cluster("service", serviceAddress)]);
        builder.Services.AddPlatformBff(builder.Configuration, options.Application).LoadFromMemory(routes, clusters);
        options.Services?.Invoke(builder.Services);

        var bff = builder.Build();
        // The platform's error middleware first; it maps the probes, as in every process.
        bff.UsePlatformWeb();
        bff.MapPlatformOpenApi();
        bff.UsePlatformBff();
        bff.MapPlatformBffSignIn();
        bff.MapPlatformBffProxy();
        return bff;
    }

    /// <summary>A cluster of the proxy: one service at <paramref name="address"/>.</summary>
    public static ClusterConfig Cluster(string id, string address) => new()
    {
        ClusterId = id,
        Destinations = new Dictionary<string, DestinationConfig> { [id] = new() { Address = address } }
    };

    /// <summary>A browser of this BFF; with <paramref name="sessionSecret"/>, one that holds that session's cookie.</summary>
    public BffBrowser Browser(string? sessionSecret = null) => new(Address, App.SessionCookieName, sessionSecret);

    /// <summary>The whole sign-in flow; the callback's answer, whose session cookie the browser now holds.</summary>
    public static async Task<HttpResponseMessage> SignInAsync(BffBrowser browser)
    {
        using var identityPage = IdentityPage();

        var login = await browser.Client.GetAsync(new Uri("login", UriKind.Relative));
        login.StatusCode.Should().Be(HttpStatusCode.Redirect, await login.Content.ReadAsStringAsync());
        var authorized = await identityPage.GetAsync(login.Headers.Location);
        return await browser.Client.GetAsync(authorized.Headers.Location);
    }

    /// <summary>
    /// The whole sign-out as a browser goes through it: the BFF's <c>/logout</c>, the identity provider's end of the
    /// sign-in, and back to the BFF. The BFF's last answer.
    /// </summary>
    public static async Task<HttpResponseMessage> SignOutAsync(BffBrowser browser)
    {
        using var identityPage = IdentityPage();

        var logout = await browser.Client.PostAsync(new Uri("logout", UriKind.Relative), content: null);
        logout.StatusCode.Should().Be(HttpStatusCode.Redirect, await logout.Content.ReadAsStringAsync());
        var ended = await identityPage.GetAsync(logout.Headers.Location);
        return await browser.Client.GetAsync(ended.Headers.Location);
    }

    /// <summary>
    /// The whole sign-in flow as a browser goes through it behind the edge proxy of an https address: every request
    /// forwarded as https, the cookies the BFF set sent back as the browser would. The callback's answer.
    /// </summary>
    public async Task<HttpResponseMessage> SignInBehindTheEdgeAsync()
    {
        using var edge = EdgeClient();
        using var identityPage = IdentityPage();

        var login = await edge.GetAsync(new Uri("login", UriKind.Relative));
        login.StatusCode.Should().Be(HttpStatusCode.Redirect, await login.Content.ReadAsStringAsync());
        var authorized = await identityPage.GetAsync(login.Headers.Location);

        // The identity provider sends the browser back to the public address; the edge brings it here over plain http.
        using var callback = new HttpRequestMessage(HttpMethod.Get, new Uri(authorized.Headers.Location!.PathAndQuery, UriKind.Relative));
        callback.Headers.Add("Cookie", CookiesOf(login));
        return await edge.SendAsync(callback);
    }

    /// <summary>A client of this BFF as its edge proxy is: plain http on the loopback, naming https as the browser's scheme.</summary>
    public HttpClient EdgeClient()
    {
        var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false, UseProxy = false })
        {
            BaseAddress = Address
        };
        client.DefaultRequestHeaders.Add(ForwardedProto, Uri.UriSchemeHttps);
        return client;
    }

    /// <summary>A session put straight into the store, its access token expiring at <paramref name="expiresAt"/>; its secret.</summary>
    public async Task<string> SeedSessionAsync(string accessToken, DateTimeOffset expiresAt)
    {
        var secret = SessionSecret.Create();
        using var scope = Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ISessionStore>().SaveAsync(new BffSession
        {
            SessionId = GuidV7.NewGuid().ToString("N"),
            StoreKey = SessionSecret.StoreKeyOf(secret),
            AccessToken = accessToken,
            RefreshToken = FakeIdentityServer.SignedInRefreshToken,
            AccessTokenExpiresAtUtc = expiresAt,
            UserId = GuidV7.NewGuid().ToString(),
            SignedInAtUtc = Services.GetRequiredService<TimeProvider>().GetUtcNow()
        });
        return secret;
    }

    /// <summary>The session the browser's cookie opens, or null.</summary>
    public Task<BffSession?> SessionOfAsync(BffBrowser browser) =>
        browser.SessionSecret is { } secret ? SessionOfAsync(secret) : Task.FromResult<BffSession?>(null);

    /// <summary>The session a cookie's secret opens, or null.</summary>
    public async Task<BffSession?> SessionOfAsync(string secret)
    {
        using var scope = Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ISessionStore>().GetAsync(SessionSecret.StoreKeyOf(secret));
    }

    /// <summary>
    /// An access token that is a JWT expiring at <paramref name="expiresAt"/>, granting <paramref name="scope"/> when given;
    /// unsigned: the BFF reads it, never validates it.
    /// </summary>
    public static string AccessTokenExpiringAt(DateTimeOffset expiresAt, string? scope = null)
    {
        var payload = new Dictionary<string, object> { ["sub"] = "fake-subject", ["exp"] = expiresAt.ToUnixTimeSeconds() };
        if (scope is not null)
        {
            payload["scope"] = scope;
        }

        return $"{Encode(new { alg = "none", typ = "JWT" })}.{Encode(payload)}.";
    }

    /// <summary>The cookies an answer sets, as a browser sends them back.</summary>
    public static string CookiesOf(HttpResponseMessage response) =>
        string.Join("; ", response.Headers.GetValues("Set-Cookie").Select(cookie => cookie.Split(';')[0]));

    /// <summary>The cookie an answer sets under <paramref name="name"/>, its attributes included.</summary>
    public static string SetCookie(HttpResponseMessage response, string name) =>
        response.Headers.GetValues("Set-Cookie").Single(cookie => cookie.StartsWith($"{name}=", StringComparison.Ordinal));

    /// <summary>The cookie the identity provider's client keeps the sign-in's state in, as <c>/login</c> sets it.</summary>
    public static string StateCookie(HttpResponseMessage login) =>
        login.Headers.GetValues("Set-Cookie").Single(cookie => cookie.StartsWith("OpenIddict.Client.State", StringComparison.Ordinal));

    /// <summary>The attributes of a <c>Set-Cookie</c>, lower case, without its value.</summary>
    public static IReadOnlyList<string> AttributesOf(string setCookie) =>
        [.. setCookie.Split(';').Skip(1).Select(attribute => attribute.Trim().ToLowerInvariant())];

    public async ValueTask DisposeAsync()
    {
        await _bff.DisposeAsync();
        await _service.DisposeAsync();
        if (_ownsIdentity)
        {
            await Identity.DisposeAsync();
        }
    }

    // The identity provider's pages, as the browser reaches them: their redirects are read, not followed.
    private static HttpClient IdentityPage() => new(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false });

    private static async Task<WebApplication> StartEchoServiceAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var service = builder.Build();
        service.MapGet("/api/{**rest}", (HttpRequest request) => request.Headers.Authorization.ToString());
        service.MapGet("/api/headers/cookie", (HttpRequest request) => request.Headers.Cookie.ToString());

        // A hub's connection as a WebSocket the service echoes back.
        service.UseWebSockets();
        service.Map("/hubs/echo", EchoAsync);
        await service.StartAsync();
        return service;
    }

    private static async Task EchoAsync(HttpContext context)
    {
        using var socket = await context.WebSockets.AcceptWebSocketAsync();
        var buffer = new byte[1024];
        while (true)
        {
            var received = await socket.ReceiveAsync(buffer, context.RequestAborted);
            if (received.MessageType == WebSocketMessageType.Close)
            {
                await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, null, context.RequestAborted);
                return;
            }

            await socket.SendAsync(buffer.AsMemory(0, received.Count), received.MessageType, received.EndOfMessage, context.RequestAborted);
        }
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static string Encode<T>(T value) => Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(value));
}
