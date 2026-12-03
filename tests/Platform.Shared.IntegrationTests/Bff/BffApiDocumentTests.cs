using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Platform.Shared.Testing;
using Platform.Shared.Web;

namespace Platform.Shared.IntegrationTests.Bff;

/// <summary>
/// The sign-in's routes in a BFF's API document: each a navigation of the browser answered by a redirect — and by the
/// platform's problem when the session store cannot be reached — never a 200 it does not give; each named, described and
/// under the sign-in's tag, which the document describes; the document passes every check a BFF's test runs.
/// </summary>
[TestFixture]
public sealed class BffApiDocumentTests
{
    private BffTestHost _host = null!;
    private JsonElement _document;

    [OneTimeSetUp]
    public async Task OneTimeSetUp()
    {
        _host = await BffTestHost.StartAsync(new BffTestHostOptions
        {
            Settings = new Dictionary<string, string?>
            {
                [$"{DiagnosticsOptions.SectionName}:{nameof(DiagnosticsOptions.ApiDocument)}"] = "true"
            }
        });
        using var client = new HttpClient { BaseAddress = _host.Address };
        _document = await client.GetFromJsonAsync<JsonElement>("openapi/v1.json");
    }

    [OneTimeTearDown]
    public async Task OneTimeTearDown() => await _host.DisposeAsync();

    [TestCase("get", "/login")]
    [TestCase("get", "/signin-oidc")]
    [TestCase("post", "/logout")]
    [TestCase("get", "/signout-callback-oidc")]
    public void ASignInRoute_ShouldBeARedirect(string method, string path) =>
        Operation(method, path).GetProperty("responses").EnumerateObject()
            .Select(response => response.Name).Should().Equal("302", "503");

    [TestCase("get", "/login", "SignIn")]
    [TestCase("get", "/signin-oidc", "CompleteSignIn")]
    [TestCase("post", "/logout", "SignOut")]
    [TestCase("get", "/signout-callback-oidc", "CompleteSignOut")]
    public void ASignInRoute_ShouldBeNamedAndDescribed_UnderTheSignInTag(string method, string path, string name)
    {
        var operation = Operation(method, path);

        Text(operation, "operationId").Should().Be(name);
        Text(operation, "summary").Should().NotBeNullOrEmpty();
        Text(operation, "description").Should().NotBeNullOrEmpty();
        operation.GetProperty("tags").EnumerateArray().Select(tag => tag.GetString()).Should().Equal(PlatformApiTags.SignIn);
    }

    [Test]
    public void TheSignInsTag_ShouldBeDescribed() =>
        _document.GetProperty("tags").EnumerateArray()
            .Where(tag => Text(tag, "name") == PlatformApiTags.SignIn)
            .Select(tag => Text(tag, "description"))
            .Should().ContainSingle().Which.Should().NotBeNullOrEmpty();

    [Test]
    public void TheDocument_ShouldPassTheChecksABffRunsOnItsOwn() => ApiDocumentChecks.ProblemsOf(_document).ShouldBeNone();

    [Test]
    public void ACaller_ShouldProveItselfByTheSessionsCookie_AndTheCsrfHeader()
    {
        var proofs = _host.Services.GetServices<PlatformApiSecurity>().ToList();

        proofs.Select(proof => (proof.Scheme.In, proof.Scheme.Name)).Should().BeEquivalentTo(
        [
            (Microsoft.OpenApi.ParameterLocation.Cookie, _host.App.SessionCookieName),
            (Microsoft.OpenApi.ParameterLocation.Header, "X-CSRF")
        ]);
    }

    private JsonElement Operation(string method, string path) =>
        _document.GetProperty("paths").GetProperty(path).GetProperty(method);

    private static string? Text(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) ? value.GetString() : null;
}
