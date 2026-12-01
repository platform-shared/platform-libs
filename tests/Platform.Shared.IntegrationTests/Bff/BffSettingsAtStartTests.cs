using FluentAssertions;
using NUnit.Framework;

namespace Platform.Shared.IntegrationTests.Bff;

/// <summary>
/// A BFF with a missing or invalid setting of the package's does not start, and the error names the key. Each case starts
/// from the whole, valid environment of the test host and breaks one key of it.
/// </summary>
[TestFixture]
public sealed class BffSettingsAtStartTests
{
    [TestCase("Bff:Authority", "", "Bff:Authority must be an absolute http(s) address")]
    [TestCase("Bff:Authority", "ftp://identity.example", "Bff:Authority must be an absolute http(s) address")]
    [TestCase("Bff:Authority", "http://identity.example", "Bff:Authority must be an https address")]
    [TestCase("Bff:RedirectUri", "", "Bff:RedirectUri must be an absolute http(s) address")]
    [TestCase("Bff:RedirectUri", "http://bff.example/signin-oidc", "Bff:RedirectUri must be an https address")]
    [TestCase("Bff:PostLogoutRedirectUri", "", "Bff:PostLogoutRedirectUri must be an absolute http(s) address")]
    [TestCase("Bff:PostLogoutRedirectUri", "http://bff.example/signout-callback-oidc", "Bff:PostLogoutRedirectUri must be an https address")]
    [TestCase("Bff:RedirectUri", "http://127.0.0.1:5200/callback", "Bff:RedirectUri must end with the path /signin-oidc")]
    [TestCase("Bff:PostLogoutRedirectUri", "http://127.0.0.1:5200/signed-out", "Bff:PostLogoutRedirectUri must end with the path /signout-callback-oidc")]
    [TestCase("Bff:ClientId", "", "Bff:ClientId is required")]
    [TestCase("Bff:ClientSecret", "", "Bff:ClientSecret is required")]
    [TestCase("Bff:SessionSlidingExpiration", "00:00:00", "Bff:SessionSlidingExpiration must be positive")]
    [TestCase("Bff:SessionAbsoluteExpiration", "00:00:00", "Bff:SessionAbsoluteExpiration must be positive when it is set")]
    [TestCase("Bff:SessionCheckInterval", "00:00:00", "Bff:SessionCheckInterval must be positive")]
    [TestCase("Bff:RefreshWindow", "-00:00:01", "Bff:RefreshWindow must not be negative")]
    [TestCase("Platform:Version", "", "Platform:Version is required")]
    [TestCase("ConnectionStrings:redis", "", "ConnectionStrings:redis")]
    public async Task AnInvalidSetting_ShouldStopTheStart_NamingItsKey(string key, string value, string named)
    {
        var start = () => BffTestHost.StartAsync(new BffTestHostOptions
        {
            Settings = new Dictionary<string, string?> { [key] = value }
        });

        await start.Should().ThrowAsync<Exception>().Where(failure => failure.ToString().Contains(named));
    }
}
