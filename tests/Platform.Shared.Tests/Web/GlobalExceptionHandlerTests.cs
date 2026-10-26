using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using FluentValidation;
using FluentValidation.Results;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Platform.Shared.Kernel.Primitives;
using Platform.Shared.Web;

namespace Platform.Shared.Tests.Web;

/// <summary>
/// Verifies the centralized <see cref="GlobalExceptionHandler"/> maps exceptions to the
/// right HTTP status + ProblemDetails shape, over the real exception-handler pipeline
/// (AddPlatformWeb + UseExceptionHandler). Covers the paths that previously fell through
/// to 500: FluentValidation validation and EF Core concurrency conflicts.
/// </summary>
[TestFixture]
public class GlobalExceptionHandlerTests
{
    private static WebApplication BuildApp(string environment = "Production")
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = environment });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddPlatformWeb();

        var app = builder.Build();
        app.UseExceptionHandler();

        app.MapGet("/fluent-validation", IResult () =>
            throw new ValidationException([new ValidationFailure("Email", "Email is required")]));
        app.MapGet("/domain-not-found", IResult () =>
            throw new DomainException("Order.NotFound", "Order not found", kind: DomainErrorKind.NotFound));
        app.MapGet("/domain-conflict", IResult () =>
            throw new DomainException("Order.AlreadyShipped", "Already shipped"));
        app.MapGet("/concurrency", IResult () => throw new DbUpdateConcurrencyException());
        app.MapGet("/forbidden", IResult () => throw new UnauthorizedAccessException());
        app.MapGet("/boom", IResult () => throw new InvalidOperationException("boom"));

        return app;
    }

    private static async Task<(HttpStatusCode Status, JsonElement Body)> CallAsync(string path, string environment = "Production")
    {
        await using var app = BuildApp(environment);
        await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
        var response = await client.GetAsync(path);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return (response.StatusCode, body);
    }

    [Test]
    public async Task FluentValidation_ShouldReturn400_WithErrors()
    {
        var (status, body) = await CallAsync("/fluent-validation");

        status.Should().Be(HttpStatusCode.BadRequest);
        body.GetProperty("errorCode").GetString().Should().Be("General.Validation");
        body.GetProperty("errors").GetProperty("Email")[0].GetString().Should().Be("Email is required");
    }

    [Test]
    public async Task DomainNotFound_ShouldReturn404_WithTraceId()
    {
        var (status, body) = await CallAsync("/domain-not-found");

        status.Should().Be(HttpStatusCode.NotFound);
        body.GetProperty("errorCode").GetString().Should().Be("Order.NotFound");
        body.GetProperty("traceId").GetString().Should().NotBeNullOrEmpty("every error carries a correlation id");
    }

    [Test]
    public async Task DomainOther_ShouldReturn409()
    {
        var (status, body) = await CallAsync("/domain-conflict");

        status.Should().Be(HttpStatusCode.Conflict);
        body.GetProperty("errorCode").GetString().Should().Be("Order.AlreadyShipped");
    }

    [Test]
    public async Task Concurrency_ShouldReturn409()
    {
        var (status, body) = await CallAsync("/concurrency");

        status.Should().Be(HttpStatusCode.Conflict);
        body.GetProperty("errorCode").GetString().Should().Be("General.ConcurrencyConflict");
    }

    [Test]
    public async Task Unauthorized_ShouldReturn403()
    {
        var (status, body) = await CallAsync("/forbidden");

        status.Should().Be(HttpStatusCode.Forbidden);
        body.GetProperty("errorCode").GetString().Should().Be("General.Forbidden");
    }

    [Test]
    public async Task Unhandled_ShouldReturn500_WithoutStackTraceInProduction()
    {
        var (status, body) = await CallAsync("/boom");

        status.Should().Be(HttpStatusCode.InternalServerError);
        body.GetProperty("errorCode").GetString().Should().Be("General.Internal");
        body.TryGetProperty("stackTrace", out _).Should().BeFalse("stack traces must be masked in Production");
    }

    [Test]
    public async Task Unhandled_InDevelopment_ShouldIncludeStackTrace()
    {
        var (status, body) = await CallAsync("/boom", environment: "Development");

        status.Should().Be(HttpStatusCode.InternalServerError);
        body.TryGetProperty("stackTrace", out _).Should().BeTrue("Development exposes stack traces for debugging");
    }
}
