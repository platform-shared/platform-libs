using System.Net;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using NUnit.Framework;
using Platform.Shared.Bff;
using Platform.Shared.Kernel.Primitives;
using Platform.Shared.Testing;
using StackExchange.Redis;

namespace Platform.Shared.IntegrationTests.Bff;

/// <summary>
/// An account's access taken away at the identity provider ends every session it holds at once: each of its browsers is
/// signed out on its next request, no other account's is, and a refresh that was on its way when the sessions ended does
/// not bring one back.
/// </summary>
[TestFixture]
public sealed class BffSessionEndTests
{
    private BffTestHost _host = null!;

    [OneTimeSetUp]
    public async Task StartAsync() => _host = await BffTestHost.StartAsync();

    [OneTimeTearDown]
    public async Task StopAsync() => await _host.DisposeAsync();

    [SetUp]
    public void ResetIdentityProvider() => _host.Identity.Reset();

    [Test]
    public async Task EndingAnAccountsSessions_ShouldEndEachOfThem_AndNoOtherAccounts()
    {
        TestLog.Arrange("an account signed in on two browsers, another account on a third");
        var account = GuidV7.NewGuid().ToString();
        using var first = await SignedInAsync(account);
        using var second = await SignedInAsync(account);
        using var stranger = await SignedInAsync(GuidV7.NewGuid().ToString());

        TestLog.Act("the account's sessions are ended");
        await EndAllAsync(account);

        TestLog.Assert("both of its browsers are signed out, the other account's is not; one line names the account and how many");
        (await first.GetApiAsync("api/echo")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await second.GetApiAsync("api/echo")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await stranger.GetApiAsync("api/echo")).StatusCode.Should().Be(HttpStatusCode.OK);
        var ended = Lines(account).Should().ContainSingle().Subject;
        ended.Level.Should().Be(LogLevel.Information);
        ended.StructuredState.Should().Contain(new KeyValuePair<string, string?>("Count", "2"));
    }

    [Test]
    public async Task EndingThemAgain_ShouldChangeNothing_AndLeaveNoIndexBehind()
    {
        TestLog.Arrange("an account signed in once, its sessions ended");
        var account = GuidV7.NewGuid().ToString();
        using var browser = await SignedInAsync(account);
        await EndAllAsync(account);

        TestLog.Act("the same event comes again");
        await EndAllAsync(account);

        TestLog.Assert("nothing to end the second time, and nothing of the account is left in Redis");
        Lines(account).Select(line => line.StructuredState!.Single(pair => pair.Key == "Count").Value).Should().Equal("1", "0");
        var redis = _host.Services.GetRequiredService<IConnectionMultiplexer>().GetDatabase();
        (await redis.KeyExistsAsync($"{_host.App.Name}:account:{account}:sessions")).Should().BeFalse();
    }

    [Test]
    public async Task ARefreshThatAnswersAfterTheSessionsEnded_ShouldNotBringOneBack()
    {
        TestLog.Arrange("an account's session whose access token is due; the identity provider holds its refresh");
        _host.Identity.AccessTokenLifetime = TimeSpan.FromSeconds(1);
        var account = GuidV7.NewGuid().ToString();
        using var browser = await SignedInAsync(account);
        var secret = browser.SessionSecret!;
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _host.Identity.RefreshGate = gate;

        TestLog.Act("the browser calls the API; while its refresh is held, the account's sessions end; then the refresh answers");
        var call = browser.GetApiAsync("api/echo");
        (await Eventually.TrueAsync(() => !_host.Identity.RefreshRequests.IsEmpty)).Should().BeTrue();
        await EndAllAsync(account);
        gate.SetResult();
        var response = await call;

        TestLog.Assert("the call is refused and the session stays ended");
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await _host.SessionOfAsync(secret)).Should().BeNull();
    }

    [Test]
    public async Task ASession_ShouldBeKeptUnderItsAccount_ForAsLongAsItLives()
    {
        var account = GuidV7.NewGuid().ToString();
        using var browser = await SignedInAsync(account);
        var session = await _host.SessionOfAsync(browser);

        var redis = _host.Services.GetRequiredService<IConnectionMultiplexer>().GetDatabase();
        var index = $"{_host.App.Name}:account:{account}:sessions";

        (await redis.SetMembersAsync(index)).Select(member => member.ToString()).Should().Equal(session!.StoreKey);
        (await redis.KeyTimeToLiveAsync(index)).Should().BePositive().And.BeLessThanOrEqualTo(TimeSpan.FromHours(1));
    }

    private async Task<BffBrowser> SignedInAsync(string account)
    {
        _host.Identity.Subject = account;
        var browser = _host.Browser();
        await BffTestHost.SignInAsync(browser);
        return browser;
    }

    private async Task EndAllAsync(string account)
    {
        using var scope = _host.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<BffAccountSessions>().EndAllAsync(account);
    }

    private List<FakeLogRecord> Lines(string account) =>
        [.. _host.Services.GetFakeLogCollector().GetSnapshot().Where(record => record.Id.Name == nameof(BffLog.AccountSessionsEnded)
            && record.StructuredState != null
            && record.StructuredState.Contains(new KeyValuePair<string, string?>("AccountId", account)))];
}
