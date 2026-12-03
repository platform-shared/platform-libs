using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi;
using NUnit.Framework;
using Platform.Shared.Bff;
using Platform.Shared.Testing;
using Platform.Shared.Web;
using Yarp.ReverseProxy.Configuration;
using Yarp.ReverseProxy.Transforms;

namespace Platform.Shared.IntegrationTests.Bff;

/// <summary>
/// A BFF's API document says what its app calls. Its sign-in's routes: each a navigation of the browser answered by a
/// redirect — and by the platform's problem when the session store cannot be reached — each named, described and under
/// the sign-in's tag, which the document describes. Beside them, every operation its proxy carries, read from the
/// document of the service behind it: named by the path the app calls, asking for the session's cookie and under
/// <c>/api</c> the CSRF header, naming the answers the BFF gives on the way, with the schemas and tags it uses. The
/// document passes every check a BFF's test runs.
/// </summary>
[TestFixture]
public sealed class BffApiDocumentTests
{
    private const string ItemPath = "/api/catalog/items/{id}";
    private const string PicturePath = "/pictures/{id}";

    private WebApplication _catalog = null!;
    private BffTestHost _host = null!;
    private JsonElement _document;

    [OneTimeSetUp]
    public async Task OneTimeSetUp()
    {
        _catalog = await CatalogService.StartAsync();
        _host = await StartBffAsync(CatalogRoutes(), withLimits: true);
        using var client = new HttpClient { BaseAddress = _host.Address };
        _document = await client.GetFromJsonAsync<JsonElement>(OpenApiExtensions.DocumentPath.TrimStart('/'));
    }

    [OneTimeTearDown]
    public async Task OneTimeTearDown()
    {
        await _host.DisposeAsync();
        await _catalog.DisposeAsync();
    }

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
    public void TheSignInsTag_ShouldBeDescribed() => TagDescription(PlatformApiTags.SignIn).Should().NotBeNullOrEmpty();

    [Test]
    public void TheDocument_ShouldPassTheChecksABffRunsOnItsOwn() => ApiDocumentChecks.ProblemsOf(_document).ShouldBeNone();

    [Test]
    public void ACaller_ShouldProveItselfByTheSessionsCookie_AndTheCsrfHeader()
    {
        var proofs = _host.Services.GetServices<PlatformApiSecurity>().ToList();

        proofs.Select(proof => (proof.Scheme.In, proof.Scheme.Name)).Should().BeEquivalentTo(
        [
            (ParameterLocation.Cookie, _host.App.SessionCookieName),
            (ParameterLocation.Header, CsrfHeaderMiddleware.HeaderName)
        ]);
    }

    [Test]
    public void AProxiedOperation_ShouldBeNamedByThePathTheAppCalls_AsTheServiceDescribesIt()
    {
        var operation = Operation("get", ItemPath);

        Text(operation, "operationId").Should().Be(nameof(CatalogEndpoints.GetCatalogItem));
        Text(operation, "summary").Should().Be("Read one item of the catalog");
        operation.GetProperty("parameters")[0].GetProperty("description").GetString().Should().Be("The id of the item to read.");
    }

    [Test]
    public void AnOperationOfARoutesPattern_ShouldBeNamedThere_AndThereOnly()
    {
        var carried = Paths().Where(path => path.Contains("catalog", StringComparison.Ordinal) || path.Contains("picture", StringComparison.Ordinal));

        carried.Should().BeEquivalentTo(ItemPath, PicturePath);
        Text(Operation("get", PicturePath), "operationId").Should().Be(nameof(CatalogEndpoints.GetCatalogItemPicture));
    }

    [Test]
    public void WhatTheProxyDoesNotCarry_ShouldNotBeInIt()
    {
        Paths().Where(path => path.Contains("withdraw", StringComparison.Ordinal)).ShouldBeNone();
        Schemas().Should().Contain(nameof(CatalogItem)).And.NotContain(nameof(WithdrawnItem));
        _document.GetProperty("tags").EnumerateArray().Select(tag => Text(tag, "name")).Should().NotContain(CatalogService.AdminTag);
    }

    [TestCase(ItemPath, new[] { BffSessionAuthenticationHandler.SchemeName, CsrfHeaderMiddleware.HeaderName })]
    [TestCase(PicturePath, new[] { BffSessionAuthenticationHandler.SchemeName })]
    public void AProxiedOperation_ShouldAskForTheSessionsCookie_AndUnderTheApiTheCsrfHeader(string path, string[] proofs)
    {
        Operation("get", path).GetProperty("security").EnumerateArray()
            .SelectMany(requirement => requirement.EnumerateObject().Select(scheme => scheme.Name))
            .Should().BeEquivalentTo(proofs, "the browser holds no token — the BFF does");
        _document.GetProperty("components").GetProperty("securitySchemes").TryGetProperty("Bearer", out _).Should().BeFalse();
    }

    [TestCase(ItemPath, new[] { "200", "401", "403", "404", "429", "502", "503" })]
    [TestCase(PicturePath, new[] { "200", "401", "502", "503" })]
    public void AProxiedOperation_ShouldNameEveryAnswer_TheServicesAndTheBffsOnTheWay(string path, string[] statuses) =>
        Operation("get", path).GetProperty("responses").EnumerateObject().Select(response => response.Name)
            .Should().Equal(statuses);

    [TestCase("401", new[] { "General.Unauthorized" })]
    [TestCase("403", new[] { CsrfHeaderMiddleware.ErrorCode })]
    [TestCase("404", new[] { CatalogService.NotFound })]
    [TestCase("429", new[] { "General.TooManyRequests" })]
    [TestCase("502", new[] { "General.UpstreamFailure" })]
    [TestCase("503", new[] { "General.ServiceUnavailable" })]
    public void AProxiedOperationsErrorAnswer_ShouldNameItsCodes(string status, string[] codes) =>
        Codes(Operation("get", ItemPath), status).Should().Equal(codes);

    [Test]
    public void AServicesTag_ShouldComeWithItsDescription() => TagDescription(CatalogService.Tag).Should().Be(CatalogService.TagHolds);

    [Test]
    public async Task AnAdminAppsProxiedOperation_ShouldNameItsAdminRefusal()
    {
        var admin = BffTestHost.Application with { RequiresAdmin = true };
        await using var host = await StartBffAsync(CatalogRoutes(), withLimits: false, admin);

        var document = await DocumentOfAsync(host);

        Codes(document.GetProperty("paths").GetProperty(ItemPath).GetProperty("get"), "403")
            .Should().Equal(CsrfHeaderMiddleware.ErrorCode, "General.Forbidden");
    }

    [Test]
    public async Task AServiceWhoseDocumentCannotBeRead_ShouldFailTheBffsDocument()
    {
        await using var host = await StartBffAsync(
            ([CatalogRoute()], [BffTestHost.Cluster("catalog", BffTestHost.ClosedAddress)]), withLimits: false);
        using var client = new HttpClient { BaseAddress = host.Address };

        var response = await client.GetAsync(new Uri(OpenApiExtensions.DocumentPath.TrimStart('/'), UriKind.Relative));

        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError, "a partial document would leave the app's types short");
    }

    [TestCase("/shop")]
    [TestCase("/shop/")]
    public async Task AServiceWhoseAddressHasAPath_ShouldBeReadUnderIt_AsTheProxyCallsIt(string path)
    {
        await using var shop = await CatalogService.StartAsync(pathBase: "/shop");
        await using var host = await StartBffAsync(
            ([CatalogRoute()], [BffTestHost.Cluster("catalog", shop.Urls.Single() + path)]), withLimits: false);
        using var client = new HttpClient { BaseAddress = host.Address };

        var response = await client.GetAsync(new Uri(OpenApiExtensions.DocumentPath.TrimStart('/'), UriKind.Relative));

        response.StatusCode.Should().Be(HttpStatusCode.OK, "the service's document is where the proxy sends its requests: under the address's path");
        var document = await response.Content.ReadFromJsonAsync<JsonElement>();
        document.GetProperty("paths").TryGetProperty(ItemPath, out _).Should().BeTrue();
    }

    [Test]
    public async Task AnOperationIdTheDocumentHoldsAlready_ShouldFailIt()
    {
        // The whole service under a second path: its probes' operations are the BFF's own probes'.
        var mirror = new RouteConfig
        {
            RouteId = "mirror",
            ClusterId = "catalog",
            Match = new RouteMatch { Path = "/api/mirror/{**rest}" }
        }.WithTransformPathRemovePrefix("/api/mirror");
        await using var host = await StartBffAsync(([CatalogRoute(), mirror], [CatalogCluster()]), withLimits: false);
        using var client = new HttpClient { BaseAddress = host.Address };

        var response = await client.GetAsync(new Uri(OpenApiExtensions.DocumentPath.TrimStart('/'), UriKind.Relative));

        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError, "two operations of one id would be one client function");
    }

    [Test]
    public void ASchemaOfANameTheDocumentHolds_ShouldBeTakenOnlyWhenItSaysTheSame()
    {
        var document = new OpenApiDocument();
        BffApiDocument.AddSchema(document, nameof(CatalogItem), Item("An item of the catalog."), "catalog");

        var same = () => BffApiDocument.AddSchema(document, nameof(CatalogItem), Item("An item of the catalog."), "shop");
        var another = () => BffApiDocument.AddSchema(document, nameof(CatalogItem), Item("An item of the shop."), "shop");

        same.Should().NotThrow();
        another.Should().Throw<InvalidOperationException>().WithMessage($"*{nameof(CatalogItem)}*shop*");
    }

    private (IReadOnlyList<RouteConfig> Routes, IReadOnlyList<ClusterConfig> Clusters) CatalogRoutes() =>
    (
        [
            CatalogRoute(),
            // An image read by an <img>, outside /api: its path set by a pattern of the service's.
            new RouteConfig
            {
                RouteId = "pictures",
                ClusterId = "catalog",
                Match = new RouteMatch { Path = "/pictures/{id:guid}", Methods = ["GET"] }
            }.WithTransformPathRouteValues(new Microsoft.AspNetCore.Http.PathString("/catalog/items/{id}/picture"))
        ],
        [CatalogCluster()]
    );

    private static RouteConfig CatalogRoute() => new RouteConfig
    {
        RouteId = "catalog",
        ClusterId = "catalog",
        Match = new RouteMatch { Path = "/api/catalog/{**rest}" }
    }.WithTransformPathRemovePrefix("/api");

    private ClusterConfig CatalogCluster() => BffTestHost.Cluster("catalog", _catalog.Urls.Single());

    private static Task<BffTestHost> StartBffAsync(
        (IReadOnlyList<RouteConfig> Routes, IReadOnlyList<ClusterConfig> Clusters) proxy,
        bool withLimits,
        BffApplication? application = null)
    {
        var limits = new Dictionary<string, string?>
        {
            ["RateLimiting:PermitLimit"] = "100",
            ["RateLimiting:WindowSeconds"] = "60",
            ["RateLimiting:ReadPermitLimit"] = "100",
            ["RateLimiting:ReadWindowSeconds"] = "60"
        };
        return BffTestHost.StartAsync(new BffTestHostOptions
        {
            Application = application ?? BffTestHost.Application,
            Proxy = proxy,
            Settings = new Dictionary<string, string?>
            {
                [$"{DiagnosticsOptions.SectionName}:{nameof(DiagnosticsOptions.ApiDocument)}"] = "true"
            },
            Services = withLimits
                ? services => services.AddPlatformRateLimiting(new ConfigurationBuilder().AddInMemoryCollection(limits).Build())
                : null
        });
    }

    private static async Task<JsonElement> DocumentOfAsync(BffTestHost host)
    {
        using var client = new HttpClient { BaseAddress = host.Address };
        return await client.GetFromJsonAsync<JsonElement>(OpenApiExtensions.DocumentPath.TrimStart('/'));
    }

    private static OpenApiSchema Item(string description) => new()
    {
        Type = JsonSchemaType.Object,
        Description = description,
        Properties = new Dictionary<string, IOpenApiSchema> { ["name"] = new OpenApiSchema { Type = JsonSchemaType.String } }
    };

    private JsonElement Operation(string method, string path) =>
        _document.GetProperty("paths").GetProperty(path).GetProperty(method);

    private List<string> Paths() => [.. _document.GetProperty("paths").EnumerateObject().Select(path => path.Name)];

    private List<string> Schemas() =>
        [.. _document.GetProperty("components").GetProperty("schemas").EnumerateObject().Select(schema => schema.Name)];

    private string? TagDescription(string name) =>
        _document.GetProperty("tags").EnumerateArray().Where(tag => Text(tag, "name") == name)
            .Select(tag => Text(tag, "description")).Should().ContainSingle().Subject;

    private static IEnumerable<string?> Codes(JsonElement operation, string status) =>
        operation.GetProperty("responses").GetProperty(status).GetProperty(ApiDocumentErrors.CodesExtension)
            .EnumerateArray().Select(code => code.GetString());

    private static string? Text(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) ? value.GetString() : null;
}
