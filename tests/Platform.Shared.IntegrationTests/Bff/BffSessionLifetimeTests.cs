using System.Net;
using System.Net.WebSockets;
using System.Text;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using NUnit.Framework;
using Platform.Shared.Bff;
using Platform.Shared.Testing;
using StackExchange.Redis;

namespace Platform.Shared.IntegrationTests.Bff;

/// <summary>
/// A session's life in an application with a cap: a person's request renews its idle time, never past the cap counted from
/// the sign-in, while a request the app marks as its own leaves the idle time running; a hub's connection, checked at its
/// start only, ends once its session is gone.
/// </summary>
[TestFixture]
public sealed class BffSessionLifetimeTests
{
    private static readonly TimeSpan Cap = TimeSpan.FromMinutes(10);

    /// <summary>The BFF's clock: a test moves it instead of waiting; Redis keeps its own time, which the tests read.</summary>
    private readonly FakeTimeProvider _clock = new(TimeProvider.System.GetUtcNow());

    private BffTestHost _host = null!;

    [OneTimeSetUp]
    public async Task StartAsync() => _host = await BffTestHost.StartAsync(new BffTestHostOptions
    {
        Settings = new Dictionary<string, string?> { ["Bff:SessionAbsoluteExpiration"] = Cap.ToString("c") },
        Services = services => services.AddSingleton<TimeProvider>(_clock)
    });

    [OneTimeTearDown]
    public async Task StopAsync() => await _host.DisposeAsync();

    [Test]
    public async Task APersonsRequest_ShouldRenewTheIdleTime_AndOneTheAppMakesByItselfNot()
    {
        TestLog.Arrange("a session idle long enough to have thirty seconds left");
        var secret = await SeedSessionAsync();
        await Redis.KeyExpireAsync(SessionKey(secret), TimeSpan.FromSeconds(30));
        using var browser = _host.Browser(secret);

        TestLog.Act("the app calls by itself, then the person");
        (await browser.GetApiAsync("api/poll", background: true)).StatusCode.Should().Be(HttpStatusCode.OK);
        var leftAfterTheApps = await Redis.KeyTimeToLiveAsync(SessionKey(secret));
        (await browser.GetApiAsync("api/act")).StatusCode.Should().Be(HttpStatusCode.OK);
        var leftAfterThePersons = await Redis.KeyTimeToLiveAsync(SessionKey(secret));

        TestLog.Assert("the app's call left the idle time running; the person's renewed it — up to the cap, the shorter here");
        leftAfterTheApps.Should().BeLessThanOrEqualTo(TimeSpan.FromSeconds(30));
        leftAfterThePersons.Should().BeGreaterThan(TimeSpan.FromSeconds(30)).And.BeLessThanOrEqualTo(Cap);
    }

    [Test]
    public async Task ASession_ShouldEndAtItsCap_HoweverItIsUsed()
    {
        TestLog.Arrange("a session nine minutes into its ten");
        var secret = await SeedSessionAsync();
        using var browser = _host.Browser(secret);
        _clock.Advance(Cap - TimeSpan.FromMinutes(1));

        TestLog.Act("the person uses it, and again two minutes later");
        var used = await browser.GetApiAsync("api/act");
        var leftAfterUse = await Redis.KeyTimeToLiveAsync(SessionKey(secret));
        _clock.Advance(TimeSpan.FromMinutes(2));
        var pastTheCap = await browser.GetApiAsync("api/act");

        TestLog.Assert("the use renewed it only to the cap; past the cap it is no session");
        used.StatusCode.Should().Be(HttpStatusCode.OK);
        leftAfterUse.Should().BeLessThanOrEqualTo(TimeSpan.FromMinutes(1));
        pastTheCap.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Test]
    public async Task AHubsConnection_ShouldLiveWhileItsSessionDoes_AndEndOnceItIsGone()
    {
        TestLog.Arrange("a hub's connection through the BFF on a live session that has idled a while");
        var secret = await SeedSessionAsync();
        await Redis.KeyExpireAsync(SessionKey(secret), TimeSpan.FromSeconds(30));
        using var socket = new ClientWebSocket();
        socket.Options.SetRequestHeader("Cookie", $"{_host.App.SessionCookieName}={secret}");
        await socket.ConnectAsync(new Uri($"ws://{_host.Address.Authority}/hubs/echo"), CancellationToken.None);
        (await Redis.KeyTimeToLiveAsync(SessionKey(secret))).Should().BeLessThanOrEqualTo(
            TimeSpan.FromSeconds(30), "a connection is no person's request: it leaves the idle time running");

        TestLog.Act("a check comes while the session lives; then the session ends, and the next check comes");
        _clock.Advance(TimeSpan.FromMinutes(1));
        var echoed = await EchoAsync(socket, "still here");
        await Redis.KeyDeleteAsync(SessionKey(secret));
        _clock.Advance(TimeSpan.FromMinutes(1));

        TestLog.Assert("the connection lived on while the session did, and ends once it is gone");
        echoed.Should().Be("still here");
        using var patience = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var next = async () => await socket.ReceiveAsync(new byte[16], patience.Token);
        await next.Should().ThrowAsync<WebSocketException>("the BFF aborts the connection; a timeout would be no end");
    }

    /// <summary>Sends <paramref name="text"/> over the hub's connection and reads what the service echoes.</summary>
    private static async Task<string> EchoAsync(ClientWebSocket socket, string text)
    {
        await socket.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, endOfMessage: true, CancellationToken.None);
        var buffer = new byte[1024];
        var received = await socket.ReceiveAsync(buffer, CancellationToken.None);
        return Encoding.UTF8.GetString(buffer, 0, received.Count);
    }

    private IDatabase Redis => _host.Services.GetRequiredService<IConnectionMultiplexer>().GetDatabase();

    private string SessionKey(string secret) => $"{_host.App.Name}:sessions:{SessionSecret.StoreKeyOf(secret)}";

    /// <summary>A session signed in now by the BFF's clock, its access token living a day.</summary>
    private Task<string> SeedSessionAsync()
    {
        var expiresAt = _clock.GetUtcNow().AddDays(1);
        return _host.SeedSessionAsync(BffTestHost.AccessTokenExpiringAt(expiresAt), expiresAt);
    }
}
