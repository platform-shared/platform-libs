using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NUnit.Framework;
using OpenTelemetry;
using Platform.Shared.Testing;
using Platform.Shared.Web;

namespace Platform.Shared.Tests.Web;

/// <summary>
/// Verifies the platform error pipeline as a service wires it (<c>AddPlatformWeb</c> + <c>UsePlatformWeb</c>
/// first): a request the framework cannot bind gets a 400 problem naming the field in every environment;
/// an error status written without a body (auth challenge, unknown route, wrong method, a bare status
/// result) gets a problem with errorCode + traceId; a failure in a later middleware is still a problem;
/// and an incoming W3C <c>traceparent</c> is the traceId the client gets back, on every error path.
/// </summary>
[TestFixture]
public class ErrorPipelineTests
{
    private static WebApplication BuildApp(string environment)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = environment });
        builder.WebHost.UseUrls("http://127.0.0.1:0");

        // Every request here fails on purpose, so the handler's own warning and error logs are noise.
        builder.Logging.AddPlatformTestLogging(typeof(GlobalExceptionHandler).FullName!);
        builder.Services.AddPlatformJson();
        builder.Services.AddPlatformWeb();
        builder.Services.AddAuthentication(NoCredentialsHandler.SchemeName)
            .AddScheme<AuthenticationSchemeOptions, NoCredentialsHandler>(NoCredentialsHandler.SchemeName, null);
        builder.Services.AddAuthorization();

        var app = builder.Build();
        app.UsePlatformWeb();

        // A middleware registered after the error pipeline, like authentication or the proxy in a service.
        app.Use((context, next) => context.Request.Path == "/middleware-boom"
            ? throw new InvalidOperationException("middleware failed")
            : next(context));
        app.UseAuthentication();
        app.UseAuthorization();

        app.MapPost("/typed", (TypedRequest request) => Results.Ok());
        app.MapGet("/query", (int limit = 5) => Results.Ok(new { limit }));
        app.MapGet("/filtered", ([Microsoft.AspNetCore.Mvc.FromQuery] EnumName<SampleKind>? kind) => Results.Ok(new { kind = kind?.Value }));
        app.MapGet("/filtered-protected", ([Microsoft.AspNetCore.Mvc.FromQuery] EnumName<SampleKind>? kind) => Results.Ok()).RequireAuthorization();
        app.MapGet("/domain", IResult () =>
            throw new DomainException("Sample.NotFound", "Not found", kind: DomainErrorKind.NotFound));
        app.MapGet("/result", (HttpContext http) =>
            Result.Failure(new Error("Sample.Conflict", "Conflict", kind: DomainErrorKind.Conflict)).ToResponse(http));
        app.MapGet("/bare-forbidden", () => Results.StatusCode(StatusCodes.Status403Forbidden));
        app.MapGet("/protected", () => Results.Ok()).RequireAuthorization();

        return app;
    }

    private static HttpRequestMessage Request(string method, string path, string? json = null, string mediaType = "application/json")
        => new(new HttpMethod(method), path)
        {
            Content = json is null ? null : new StringContent(json, Encoding.UTF8, mediaType)
        };

    private static async Task<(HttpResponseMessage Response, JsonElement Body)> SendAsync(
        HttpRequestMessage request, string environment = "Production")
    {
        await using var app = BuildApp(environment);
        await app.StartAsync();

        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

        // The test's call is no part of the process's telemetry: its tracing listens across this test process, and its
        // HttpClient instrumentation would put a trace context of its own in place of a traceparent the test sets.
        HttpResponseMessage response;
        using (SuppressInstrumentationScope.Begin())
        {
            response = await client.SendAsync(request);
        }
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return (response, body);
    }

    [TestCase("Production")]
    [TestCase("Development")]
    public async Task MalformedJson_ShouldReturn400Problem_InEveryEnvironment(string environment)
    {
        var (response, body) = await SendAsync(Request("POST", "/typed", "{ not json"), environment);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest, "an unreadable body is the client's mistake, never a 500");
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        body.GetProperty("errorCode").GetString().Should().Be("General.BadRequest");
        var error = body.GetProperty("errors").EnumerateArray().Single();
        error.GetProperty("code").GetString().Should().Be("Request.InvalidJson");
        error.GetProperty("field").ValueKind.Should().Be(JsonValueKind.Null, "a syntax error names no field");
    }

    [Test]
    public async Task AQueryValueOfTheWrongType_ShouldNameItsParameter_NotEchoIt()
    {
        var (response, body) = await SendAsync(Request("GET", "/query?limit=abc"));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        body.GetProperty("errorCode").GetString().Should().Be("General.BadRequest");
        var error = body.GetProperty("errors").EnumerateArray().Single();
        error.GetProperty("field").GetString().Should().Be("limit");
        error.GetProperty("code").GetString().Should().Be("Request.InvalidValue");
        error.GetProperty("message").GetString().Should().NotContain("abc", "the client's own input is not echoed")
            .And.NotContain("Int32", "server type names never leak");
    }

    [TestCase("alpha")] // another case
    [TestCase("Gamma")] // no such member
    [TestCase("1")] // a number that names a member
    [TestCase("9")] // a number that names none
    [TestCase("")] // sent, but empty
    public async Task AnEnumInAQuery_NotSpelledAsTheResponsesSpellIt_ShouldBeRefusedUnderItsName(string value)
    {
        var (response, body) = await SendAsync(Request("GET", $"/filtered?kind={value}"));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var error = body.GetProperty("errors").EnumerateArray().Single();
        error.GetProperty("field").GetString().Should().Be("kind");
        error.GetProperty("code").GetString().Should().Be("Request.InvalidValue");
    }

    [Test]
    public async Task AWrongEnumInAQuery_FromACallerWithoutAccess_ShouldBeAnsweredAsUnauthorized()
    {
        var (response, body) = await SendAsync(Request("GET", "/filtered-protected?kind=Gamma"));

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized, "who is asking comes before what was asked");
        body.GetProperty("errorCode").GetString().Should().Be("General.Unauthorized");
        body.TryGetProperty("errors", out _).Should().BeFalse("a caller without access learns nothing of the route's parameters");
    }

    [TestCase("?kind=Beta")]
    [TestCase("")]
    public async Task AnEnumInAQuery_SpelledAsTheResponsesSpellIt_OrNotGiven_ShouldPass(string query)
    {
        var (response, _) = await SendAsync(Request("GET", $"/filtered{query}"));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [TestCase("""{"count":"abc","kind":"Alpha"}""", "count")]
    [TestCase("""{"count":"5","kind":"Alpha"}""", "count")] // a number in quotes
    [TestCase("""{"count":1,"kind":"Gamma"}""", "kind")]
    [TestCase("""{"count":1,"kind":1}""", "kind")] // a number that names a member
    [TestCase("""{"count":1,"kind":9}""", "kind")] // a number that names none
    [TestCase("""{"count":1,"kind":"Alpha","items":[{"row":"x"}]}""", "items[0].row")]
    public async Task WrongValue_ShouldNameTheFieldAsTheClientSentIt(string json, string field)
    {
        var (response, body) = await SendAsync(Request("POST", "/typed", json));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var error = body.GetProperty("errors").EnumerateArray().Single();
        error.GetProperty("field").GetString().Should().Be(field);
        error.GetProperty("code").GetString().Should().Be("Request.InvalidJson");
        error.GetProperty("message").GetString().Should().NotContain("System.", "server type names never leak");
    }

    /// <summary>
    /// Past a dictionary or a free JSON value the path's segments are keys the client made up, which the error would name
    /// and the log would write: the field stops at the property that holds them.
    /// </summary>
    [TestCase("""{"count":1,"kind":"Alpha","labels":{"made-up key":"x"}}""", "labels")]
    [TestCase("""{"count":1,"kind":"Alpha","extra":{"made-up key":1,"other":[1,}}""", "extra")]
    public async Task AKeyTheClientMadeUp_ShouldNeverBeNamed_TheFieldStoppingAtItsProperty(string json, string field)
    {
        var (response, body) = await SendAsync(Request("POST", "/typed", json));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        body.GetProperty("errors").EnumerateArray().Single().GetProperty("field").GetString().Should().Be(field);
    }

    [Test]
    public async Task MissingBody_ShouldReturn400Problem()
    {
        var (response, body) = await SendAsync(Request("POST", "/typed", ""));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        body.GetProperty("errorCode").GetString().Should().Be("General.BadRequest");
        body.TryGetProperty("errors", out _).Should().BeFalse("only a JSON failure names a field");
    }

    [Test]
    public async Task WrongContentType_ShouldReturn415Problem()
    {
        var (response, body) = await SendAsync(Request("POST", "/typed", "count=1", "text/plain"));

        response.StatusCode.Should().Be(HttpStatusCode.UnsupportedMediaType);
        body.GetProperty("errorCode").GetString().Should().Be("General.UnsupportedMediaType");
    }

    [TestCase("GET", "/no-such-route", HttpStatusCode.NotFound, "General.NotFound")]
    [TestCase("POST", "/domain", HttpStatusCode.MethodNotAllowed, "General.MethodNotAllowed")]
    [TestCase("GET", "/bare-forbidden", HttpStatusCode.Forbidden, "General.Forbidden")]
    [TestCase("GET", "/protected", HttpStatusCode.Unauthorized, "General.Unauthorized")]
    public async Task ErrorStatusWithoutABody_ShouldGetAProblemBody(
        string method, string path, HttpStatusCode status, string errorCode)
    {
        var (response, body) = await SendAsync(Request(method, path));

        response.StatusCode.Should().Be(status);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        body.GetProperty("errorCode").GetString().Should().Be(errorCode);
        body.GetProperty("traceId").GetString().Should().NotBeNullOrEmpty();
    }

    [Test]
    public async Task FailureInALaterMiddleware_ShouldStillReturnAProblem()
    {
        var (response, body) = await SendAsync(Request("GET", "/middleware-boom"));

        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        body.GetProperty("errorCode").GetString().Should().Be("General.Internal");
    }

    [TestCase("/domain")]
    [TestCase("/result")]
    public async Task OwnErrors_ShouldKeepTheirCode_AndAnswerWithProblemJson(string path)
    {
        var (response, body) = await SendAsync(Request("GET", path));

        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        body.GetProperty("errorCode").GetString().Should().StartWith("Sample.", "a status-derived code never replaces the platform's own");
    }

    [TestCase("GET", "/domain", null)]
    [TestCase("GET", "/result", null)]
    [TestCase("GET", "/no-such-route", null)]
    [TestCase("GET", "/protected", null)]
    [TestCase("POST", "/typed", "{ not json")]
    public async Task IncomingTraceparent_ShouldBeTheTraceIdOfTheError(string method, string path, string? json)
    {
        TestLog.Arrange($"a caller's traceparent on {method} {path}");
        var traceId = ActivityTraceId.CreateRandom().ToHexString();
        var request = Request(method, path, json);
        request.Headers.Add("traceparent", $"00-{traceId}-{ActivitySpanId.CreateRandom().ToHexString()}-01");

        TestLog.Act("send the request; it ends in an error");
        var (_, body) = await SendAsync(request);

        TestLog.Assert("the error body carries the caller's trace id");
        body.GetProperty("traceId").GetString().Should().Be(traceId,
            "the caller's trace continues through the service, so the id the client shows finds the request in Seq");
    }

    [Test]
    public async Task WithoutTraceparent_TheServiceShouldStartAW3CTrace()
    {
        var (_, body) = await SendAsync(Request("GET", "/domain"));

        body.GetProperty("traceId").GetString().Should().MatchRegex("^[0-9a-f]{32}$",
            "a W3C trace id the logs carry too, not the connection-level request id");
    }

    public enum SampleKind
    {
        Alpha,
        Beta
    }

    public sealed record SampleItem(int Row);

    public sealed record TypedRequest(
        int Count, SampleKind Kind, IReadOnlyList<SampleItem>? Items,
        IReadOnlyDictionary<string, int>? Labels = null, JsonElement? Extra = null);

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
