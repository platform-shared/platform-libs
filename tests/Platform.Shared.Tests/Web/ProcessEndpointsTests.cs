using System.Net;
using System.Net.Http.Json;
using System.Text.Encodings.Web;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NUnit.Framework;
using Platform.Shared.Security;
using Platform.Shared.Testing;
using Platform.Shared.Web;

namespace Platform.Shared.Tests.Web;

/// <summary>
/// The process's own endpoints stay anonymous where a service requires a user by default (the platform's
/// authorization, as every service registers it): the orchestrator probes <c>/health</c> and <c>/ready</c> without
/// credentials, <c>/version</c> is read the same way, and the OpenAPI document — published where the deployment says so,
/// whatever its environment's name — feeds the UI. Readiness against real failing dependencies is proven in the integration
/// tests.
/// </summary>
[TestFixture]
public sealed class ProcessEndpointsTests
{
    private const string ApiDocumentKey = $"{DiagnosticsOptions.SectionName}:{nameof(DiagnosticsOptions.ApiDocument)}";

    private WebApplication _app = null!;
    private HttpClient _client = null!;

    [OneTimeSetUp]
    public async Task OneTimeSetUp()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.AddPlatformTestLogging();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { [ApiDocumentKey] = "true" });
        builder.Services.AddPlatformJson();
        builder.Services.AddPlatformWeb();
        builder.Services.AddOpenApi(options => options.UsePlatformDocument("Sample service", "A process's own routes."));
        builder.Services.AddAuthentication(NoCredentialsHandler.SchemeName)
            .AddScheme<AuthenticationSchemeOptions, NoCredentialsHandler>(NoCredentialsHandler.SchemeName, null);
        builder.Services.AddPlatformAuthorization();

        _app = builder.Build();
        _app.UsePlatformWeb();
        _app.MapPlatformOpenApi();
        _app.UseAuthentication();
        _app.UseAuthorization();
        _app.MapPlatformVersion("sample");
        _app.MapGet("/business", () => Results.Ok());
        _app.MapGet("/filtered", ([Microsoft.AspNetCore.Mvc.FromQuery] EnumName<SampleKind>? kind) => Results.Ok());

        await _app.StartAsync();
        _client = new HttpClient { BaseAddress = new Uri(_app.Urls.First()) };
    }

    [OneTimeTearDown]
    public async Task OneTimeTearDown()
    {
        _client.Dispose();
        await _app.DisposeAsync();
    }

    [TestCase("/health")]
    [TestCase("/ready")]
    [TestCase("/version")]
    [TestCase("/openapi/v1.json")]
    [TestCase("/scalar/v1")]
    public async Task ProcessEndpoint_UnderADefaultPolicyRequiringAUser_ShouldStayAnonymous(string path)
    {
        var response = await _client.GetAsync(path);

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
    }

    [TestCase("Development")]
    [TestCase("Production")]
    public async Task TheApiDocument_WithoutTheDeploymentPublishingIt_ShouldNotBeThere_WhateverTheEnvironmentsName(string environment)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = environment });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.AddPlatformTestLogging();
        builder.Services.AddPlatformJson();
        builder.Services.AddPlatformWeb();
        builder.Services.AddOpenApi(options => options.UsePlatformDocument("Sample service", "A process's own routes."));
        await using var app = builder.Build();
        app.UsePlatformWeb();
        app.MapPlatformOpenApi();
        await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

        var response = await client.GetAsync("/openapi/v1.json");
        var page = await client.GetAsync("/scalar/v1");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        page.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Test]
    public async Task TheDocumentsPage_ShouldLoadNothingFromElsewhere()
    {
        var page = await _client.GetStringAsync("/scalar/v1");

        // Every script, style and link the page loads is the process's own: a relative address, no host of its own.
        AddressesIn(page).Where(address => address.Contains("://", StringComparison.Ordinal)).ShouldBeNone();
        page.Should().Contain("\"telemetry\":false", "the vendor counts its client's requests by default");
    }

    [Test]
    public async Task TheSwaggerPage_ShouldBeGone()
    {
        var response = await _client.GetAsync("/swagger");

        // No route there: the default policy answers an anonymous caller as it answers any path it does not know.
        response.StatusCode.Should().NotBe(HttpStatusCode.OK);
    }

    private static IEnumerable<string> AddressesIn(string page) =>
        System.Text.RegularExpressions.Regex.Matches(page, "(?:src|href)=\"([^\"]*)\"").Select(match => match.Groups[1].Value);

    [Test]
    public async Task OrdinaryEndpoint_UnderTheSamePolicy_ShouldRequireAUser()
    {
        var response = await _client.GetAsync("/business");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Test]
    public async Task Ready_WithNoDependencies_ShouldBeReady_WithAnEmptyCheckList()
    {
        var body = await _client.GetFromJsonAsync<JsonElement>("/ready");

        body.GetProperty("status").GetString().Should().Be("ready");
        body.GetProperty("checks").GetArrayLength().Should().Be(0);
    }

    [Test]
    public async Task TheOpenApiDocument_ShouldDescribeAnEnumName_AsItsMembersNames()
    {
        var document = await _client.GetFromJsonAsync<JsonElement>("/openapi/v1.json");

        var parameter = document.GetProperty("paths").GetProperty("/filtered").GetProperty("get")
            .GetProperty("parameters").EnumerateArray().Single();
        var schemaName = parameter.GetProperty("schema").GetProperty("$ref").GetString()!.Split('/')[^1];
        schemaName.Should().Be(nameof(SampleKind), "the enum's own schema, not one of its wrapper");
        var schema = document.GetProperty("components").GetProperty("schemas").GetProperty(schemaName);
        schema.GetProperty("enum").EnumerateArray().Select(name => name.GetString()).Should().Equal("Alpha", "Beta");
    }

    public enum SampleKind
    {
        Alpha,
        Beta
    }

    /// <summary>An authentication scheme that never finds credentials — every protected call is challenged.</summary>
    private sealed class NoCredentialsHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        public const string SchemeName = "NoCredentials";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
            => Task.FromResult(AuthenticateResult.NoResult());
    }
}
