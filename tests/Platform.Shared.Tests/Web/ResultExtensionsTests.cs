using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Platform.Shared.Testing;
using Platform.Shared.Web;

namespace Platform.Shared.Tests.Web;

/// <summary>
/// An endpoint's answer from a <see cref="Platform.Shared.Kernel.Primitives.Result"/> (<see cref="Platform.Shared.Web.ResultExtensions"/>): a success is 204, or 200 with its
/// value, typed so the endpoint declares it; a failure is the SAME problem the exception handler writes — the status its
/// error's <see cref="DomainErrorKind"/> implies, with errorCode + traceId + params.
/// </summary>
[TestFixture]
public class ResultExtensionsTests
{
    public sealed record SampleAnswer(string Name);

    private static WebApplication BuildApp()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.AddPlatformTestLogging();
        builder.Services.AddPlatformJson();
        builder.Services.AddPlatformWeb();

        var app = builder.Build();

        app.MapGet("/done", (HttpContext http) => Result.Success().ToResponse(http));
        app.MapGet("/answer", (HttpContext http) => Result<SampleAnswer>.Success(new SampleAnswer("sample")).ToResponse(http));
        app.MapGet("/validation", (HttpContext http) => Result.Failure(new Error(
            "Sample.InvalidValue", "Invalid value",
            new Dictionary<string, object> { ["row"] = 1, ["col"] = 2 },
            DomainErrorKind.Validation)).ToResponse(http));
        app.MapGet("/conflict", (HttpContext http) => Result.Failure(new Error(
            "Sample.StateConflict", "State conflict", kind: DomainErrorKind.Conflict)).ToResponse(http));
        app.MapGet("/not-found", (HttpContext http) => Result<SampleAnswer>.Failure(new Error(
            "Sample.NotFound", "Not found", kind: DomainErrorKind.NotFound)).ToResponse(http));
        app.MapGet("/forbidden", (HttpContext http) => Result.Failure(new Error(
            "Sample.Forbidden", "Forbidden", kind: DomainErrorKind.Forbidden)).ToResponse(http));
        app.MapGet("/several", (HttpContext http) => Result.Failure(
        [
            new Error("Sample.First", "First problem", new Dictionary<string, object> { ["row"] = 1 }, DomainErrorKind.Validation),
            new Error("Sample.Second", "Second problem", kind: DomainErrorKind.Validation)
        ]).ToResponse(http));

        return app;
    }

    private static async Task<(HttpStatusCode Status, JsonElement Body)> CallAsync(string path)
    {
        await using var app = BuildApp();
        await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
        var response = await client.GetAsync(path);
        var body = response.Content.Headers.ContentLength > 0
            ? await response.Content.ReadFromJsonAsync<JsonElement>()
            : default;
        return (response.StatusCode, body);
    }

    [Test]
    public async Task ASuccess_ShouldBe204_WithNoBody()
    {
        var (status, body) = await CallAsync("/done");

        status.Should().Be(HttpStatusCode.NoContent);
        body.ValueKind.Should().Be(JsonValueKind.Undefined);
    }

    [Test]
    public async Task ASuccessWithAValue_ShouldBe200_WithTheValue()
    {
        var (status, body) = await CallAsync("/answer");

        status.Should().Be(HttpStatusCode.OK);
        body.GetProperty("name").GetString().Should().Be("sample");
    }

    [Test]
    public async Task TheAnswers_ShouldBeDeclaredByTheirEndpoints_WithTheirTypes()
    {
        await using var app = BuildApp();
        await app.StartAsync();

        IReadOnlyList<(int Status, Type? Type)> Declared(string route) => [.. app.Services.GetRequiredService<EndpointDataSource>()
            .Endpoints.OfType<RouteEndpoint>()
            .Single(endpoint => endpoint.RoutePattern.RawText == route)
            .Metadata.OfType<IProducesResponseTypeMetadata>()
            .Where(produces => produces.StatusCode < StatusCodes.Status400BadRequest)
            .Select(produces => (produces.StatusCode, produces.Type))];

        Declared("/done").Should().ContainSingle().Which.Status.Should().Be(StatusCodes.Status204NoContent);
        Declared("/answer").Should().ContainSingle().Which.Should().Be((StatusCodes.Status200OK, typeof(SampleAnswer)));
    }

    [Test]
    public async Task ValidationError_ShouldReturn422_WithCodeParamsAndTraceId()
    {
        var (status, body) = await CallAsync("/validation");

        status.Should().Be(HttpStatusCode.UnprocessableEntity);
        body.GetProperty("errorCode").GetString().Should().Be("Sample.InvalidValue");
        body.GetProperty("params").GetProperty("row").GetInt32().Should().Be(1);
        body.GetProperty("params").GetProperty("col").GetInt32().Should().Be(2);
        body.GetProperty("traceId").GetString().Should().NotBeNullOrEmpty();
    }

    [Test]
    public async Task ConflictError_ShouldReturn409()
    {
        var (status, body) = await CallAsync("/conflict");

        status.Should().Be(HttpStatusCode.Conflict);
        body.GetProperty("errorCode").GetString().Should().Be("Sample.StateConflict");
    }

    [Test]
    public async Task NotFoundError_OfAResultWithAValue_ShouldReturn404()
    {
        var (status, body) = await CallAsync("/not-found");

        status.Should().Be(HttpStatusCode.NotFound);
        body.GetProperty("errorCode").GetString().Should().Be("Sample.NotFound");
    }

    [Test]
    public async Task ForbiddenError_ShouldReturn403()
    {
        var (status, body) = await CallAsync("/forbidden");

        status.Should().Be(HttpStatusCode.Forbidden);
        body.GetProperty("errorCode").GetString().Should().Be("Sample.Forbidden");
    }

    [Test]
    public async Task SeveralErrors_ShouldListThemInTheSameShapeAsValidation()
    {
        var (status, body) = await CallAsync("/several");

        status.Should().Be(HttpStatusCode.UnprocessableEntity);
        body.GetProperty("errorCode").GetString().Should().Be("Sample.First", "the first error is the headline");
        var errors = body.GetProperty("errors").EnumerateArray().ToList();
        errors.Select(e => e.GetProperty("code").GetString()).Should().Equal("Sample.First", "Sample.Second");
        errors[0].GetProperty("field").ValueKind.Should().Be(JsonValueKind.Null, "domain errors are not about one field");
        errors[0].GetProperty("params").GetProperty("row").GetInt32().Should().Be(1);
        errors[1].GetProperty("message").GetString().Should().Be("Second problem");
    }
}
