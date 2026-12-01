using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using NUnit.Framework;
using Platform.Shared.Web;

namespace Platform.Shared.IntegrationTests.Bff;

/// <summary>
/// The sign-in's routes in a BFF's API document: each a navigation of the browser answered by a redirect — and by the
/// platform's problem when the session store cannot be reached — never a 200 it does not give.
/// </summary>
[TestFixture]
public sealed class BffApiDocumentTests
{
    [TestCase("get", "/login")]
    [TestCase("get", "/signin-oidc")]
    [TestCase("post", "/logout")]
    [TestCase("get", "/signout-callback-oidc")]
    public async Task ASignInRoute_ShouldBeARedirect(string method, string path)
    {
        await using var host = await BffTestHost.StartAsync(new BffTestHostOptions
        {
            Settings = new Dictionary<string, string?>
            {
                [$"{DiagnosticsOptions.SectionName}:{nameof(DiagnosticsOptions.ApiDocument)}"] = "true"
            }
        });
        using var client = new HttpClient { BaseAddress = host.Address };

        var document = await client.GetFromJsonAsync<JsonElement>("openapi/v1.json");

        document.GetProperty("paths").GetProperty(path).GetProperty(method).GetProperty("responses").EnumerateObject()
            .Select(response => response.Name).Should().Equal("302", "503");
    }
}
