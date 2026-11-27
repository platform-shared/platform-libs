using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Platform.Shared.Testing;

namespace Platform.Shared.IntegrationTests.Bff;

/// <summary>Whether a session's access token is due is judged by the BFF's registered clock, not the machine's.</summary>
[TestFixture]
public sealed class BffClockTests
{
    private BffTestHost _host = null!;

    [OneTimeSetUp]
    public async Task StartAsync() => _host = await BffTestHost.StartAsync(new BffTestHostOptions
    {
        Services = services => services.AddSingleton<TimeProvider>(new LaggingClock())
    });

    [OneTimeTearDown]
    public async Task StopAsync() => await _host.DisposeAsync();

    [Test]
    public async Task TheTokensExpiry_ShouldBeJudgedByTheBffsClock()
    {
        TestLog.Arrange("a BFF whose clock reads two hours ago, and a session whose access token expires in ten seconds of real time");
        var token = BffTestHost.AccessTokenExpiringAt(DateTimeOffset.UtcNow.AddSeconds(10));
        using var browser = _host.Browser(await _host.SeedSessionAsync(token, DateTimeOffset.UtcNow.AddSeconds(10)));

        TestLog.Act("the browser calls the API");
        var response = await browser.GetApiAsync("api/echo");

        TestLog.Assert("by the BFF's clock the token has two hours left: no refresh, the service gets the session's own token");
        (await response.Content.ReadAsStringAsync()).Should().Be($"Bearer {token}");
        _host.Identity.RefreshRequests.Should().BeEmpty();
    }

    private sealed class LaggingClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => TimeProvider.System.GetUtcNow().AddHours(-2);
    }
}
