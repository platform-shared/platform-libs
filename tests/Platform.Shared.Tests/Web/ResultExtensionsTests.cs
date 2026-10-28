using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Platform.Shared.Kernel.Primitives;
using Platform.Shared.Testing;
using Platform.Shared.Web;

namespace Platform.Shared.Tests.Web;

/// <summary>
/// Verifies <see cref="ResultExtensions.ToProblem(Result, HttpContext)"/> maps a typed Result/Error to
/// the SAME ProblemDetails envelope the exception handler produces: the HTTP status implied by the
/// error's <see cref="DomainErrorKind"/>, plus errorCode + traceId + params. This is the primary error
/// path for endpoints that return a Result (e.g. a state change of an aggregate), not a thrown exception.
/// </summary>
[TestFixture]
public class ResultExtensionsTests
{
    private static WebApplication BuildApp()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.AddPlatformTestLogging();
        builder.Services.AddPlatformWeb();

        var app = builder.Build();

        app.MapGet("/ok", (HttpContext http) => Result.Success().ToProblem(http));
        app.MapGet("/validation", (HttpContext http) => Result.Failure(new Error(
            "Sample.InvalidValue", "Invalid value",
            new Dictionary<string, object> { ["row"] = 1, ["col"] = 2 },
            DomainErrorKind.Validation)).ToProblem(http));
        app.MapGet("/conflict", (HttpContext http) => Result.Failure(new Error(
            "Sample.StateConflict", "State conflict", kind: DomainErrorKind.Conflict)).ToProblem(http));
        app.MapGet("/not-found", (HttpContext http) => Result.Failure(new Error(
            "Sample.NotFound", "Not found", kind: DomainErrorKind.NotFound)).ToProblem(http));
        app.MapGet("/forbidden", (HttpContext http) => Result.Failure(new Error(
            "Sample.Forbidden", "Forbidden", kind: DomainErrorKind.Forbidden)).ToProblem(http));
        app.MapGet("/several", (HttpContext http) => Result.Failure(
        [
            new Error("Sample.First", "First problem", new Dictionary<string, object> { ["row"] = 1 }, DomainErrorKind.Validation),
            new Error("Sample.Second", "Second problem", kind: DomainErrorKind.Validation)
        ]).ToProblem(http));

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
    public async Task Success_ShouldReturn200()
    {
        var (status, _) = await CallAsync("/ok");
        status.Should().Be(HttpStatusCode.OK);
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
    public async Task NotFoundError_ShouldReturn404()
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
