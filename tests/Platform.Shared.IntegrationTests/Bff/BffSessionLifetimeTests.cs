using System.Net;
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
/// the sign-in, while a request the app marks as its own leaves the idle time running.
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

    private IDatabase Redis => _host.Services.GetRequiredService<IConnectionMultiplexer>().GetDatabase();

    private string SessionKey(string secret) => $"{_host.App.Name}:sessions:{SessionSecret.StoreKeyOf(secret)}";

    /// <summary>A session signed in now by the BFF's clock, its access token living a day.</summary>
    private Task<string> SeedSessionAsync()
    {
        var expiresAt = _clock.GetUtcNow().AddDays(1);
        return _host.SeedSessionAsync(BffTestHost.AccessTokenExpiringAt(expiresAt), expiresAt);
    }
}
