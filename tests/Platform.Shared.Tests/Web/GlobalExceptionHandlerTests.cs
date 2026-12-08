using System.Data.Common;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using FluentValidation;
using FluentValidation.Results;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NUnit.Framework;
using Platform.Shared.Testing;
using Platform.Shared.Web;

namespace Platform.Shared.Tests.Web;

/// <summary>
/// Verifies the centralized <see cref="GlobalExceptionHandler"/> maps exceptions to the
/// right HTTP status + ProblemDetails shape, over the real platform pipeline
/// (AddPlatformWeb + UsePlatformWeb). Covers the paths that previously fell through
/// to 500: FluentValidation validation and EF Core concurrency conflicts.
/// </summary>
[TestFixture]
public class GlobalExceptionHandlerTests
{
    private static WebApplication BuildApp(bool stackTraces = false)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        if (stackTraces)
        {
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                [$"{DiagnosticsOptions.SectionName}:{nameof(DiagnosticsOptions.StackTraces)}"] = "true"
            });
        }

        // Every request here fails on purpose, so the handler's own warning and error logs are noise.
        builder.Logging.AddPlatformTestLogging(typeof(GlobalExceptionHandler).FullName!);
        builder.Services.AddPlatformWeb();
        builder.Services.AddSingleton<ITransientFailureClassifier, ClassifiedOutageClassifier>();

        var app = builder.Build();
        app.UsePlatformWeb();

        app.MapGet("/fluent-validation", IResult () =>
            throw new ValidationException([new ValidationFailure("Email", "Email is required") { ErrorCode = "NotEmptyValidator" }]));
        app.MapGet("/fluent-validation-rich", IResult () => throw new ValidationException(
        [
            new ValidationFailure("Lines[2].Options[0].Quantity", "Quantity must be at least 0", 99)
            {
                ErrorCode = "GreaterThanOrEqualValidator",
                FormattedMessagePlaceholderValues = new Dictionary<string, object>
                {
                    ["PropertyName"] = "Quantity",
                    ["PropertyValue"] = -5,
                    ["ComparisonValue"] = 0
                }
            },
            new ValidationFailure("ShippingAddress", "An order needs a shipping address.") { ErrorCode = "Order.ShippingAddressRequired" },
            new ValidationFailure("", "The request is inconsistent.") { ErrorCode = "PredicateValidator" }
        ]));
        app.MapGet("/domain-not-found", IResult () =>
            throw new DomainException("Order.NotFound", "Order not found", kind: DomainErrorKind.NotFound));
        app.MapGet("/domain-conflict", IResult () =>
            throw new DomainException("Order.AlreadyShipped", "Already shipped"));
        app.MapGet("/concurrency", IResult () => throw new DbUpdateConcurrencyException());
        app.MapGet("/forbidden", IResult () => throw new UnauthorizedAccessException());
        app.MapGet("/upstream", IResult () => throw new UpstreamException(
            "email-provider", "Provider rejected the call: invalid API key re_secret_123"));
        app.MapGet("/boom", IResult () => throw new InvalidOperationException("boom"));

        // EF Core wraps a provider's transient failure; the handler finds it down the chain.
        app.MapGet("/database-unavailable", IResult () => throw new InvalidOperationException(
            "An exception has been raised that is likely due to a transient failure.", new FakeDbException(transient: true)));
        app.MapGet("/database-error", IResult () => throw new FakeDbException(transient: false));
        // EF Core wraps the provider's unique violation in DbUpdateException.
        app.MapGet("/unique-violation", IResult () => throw new Microsoft.EntityFrameworkCore.DbUpdateException(
            "An error occurred while saving the entity changes.", new FakeDbException(transient: false, sqlState: "23505")));
        app.MapGet("/timeout", IResult () => throw new TimeoutException());
        app.MapGet("/classified", IResult () => throw new ClassifiedOutage());

        return app;
    }

    private static async Task<(HttpStatusCode Status, JsonElement Body)> CallAsync(string path, bool stackTraces = false)
    {
        var (status, body, _) = await CallWithHeadersAsync(path, stackTraces);
        return (status, body);
    }

    private static async Task<(HttpStatusCode Status, JsonElement Body, HttpResponseHeaders Headers)> CallWithHeadersAsync(
        string path, bool stackTraces = false)
    {
        await using var app = BuildApp(stackTraces);
        await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
        var response = await client.GetAsync(path);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return (response.StatusCode, body, response.Headers);
    }

    [TestCase("/database-unavailable")]
    [TestCase("/timeout")]
    [TestCase("/classified")]
    public async Task TemporarilyUnavailableDependency_ShouldReturn503_WithRetryAfter(string path)
    {
        var (status, body, headers) = await CallWithHeadersAsync(path);

        status.Should().Be(HttpStatusCode.ServiceUnavailable);
        body.GetProperty("errorCode").GetString().Should().Be("General.ServiceUnavailable");
        headers.RetryAfter!.Delta.Should().Be(GlobalExceptionHandler.TransientFailureRetryAfter);
    }

    [Test]
    public async Task PermanentDatabaseError_ShouldStay500()
    {
        var (status, body, headers) = await CallWithHeadersAsync("/database-error");

        status.Should().Be(HttpStatusCode.InternalServerError);
        body.GetProperty("errorCode").GetString().Should().Be("General.Internal");
        headers.RetryAfter.Should().BeNull("retrying does not fix a bug");
    }

    [Test]
    public async Task ClientAbortedRequest_ShouldLogNoError_AndWriteNoBody()
    {
        TestLog.Arrange("a request whose client went away while it was handled");
        var logger = new RecordingLogger<GlobalExceptionHandler>();
        var handler = new GlobalExceptionHandler(Options.Create(new DiagnosticsOptions()), logger, []);
        using var aborted = new CancellationTokenSource();
        await aborted.CancelAsync();
        var http = new DefaultHttpContext { RequestAborted = aborted.Token };
        http.Response.Body = new MemoryStream();

        TestLog.Act("the handler gets the cancellation the abort caused");
        var handled = await handler.TryHandleAsync(http, new OperationCanceledException(aborted.Token), CancellationToken.None);

        TestLog.Assert("handled as 499 (client closed request), no body, nothing above Debug in the log");
        handled.Should().BeTrue();
        http.Response.StatusCode.Should().Be(StatusCodes.Status499ClientClosedRequest);
        http.Response.Body.Length.Should().Be(0);
        logger.Levels.Should().OnlyContain(level => level <= LogLevel.Debug);
    }

    [Test]
    public async Task AClientGoneWhileItsRefusalIsWritten_ShouldLeaveNoError_AndBeAClosedRequest()
    {
        TestLog.Arrange("a refusal whose client went away before its answer was written - a proxy stopping at its own limit");
        var logger = new RecordingLogger<GlobalExceptionHandler>();
        var handler = new GlobalExceptionHandler(Options.Create(new DiagnosticsOptions()), logger, []);
        using var aborted = new CancellationTokenSource();
        await aborted.CancelAsync();
        var http = new DefaultHttpContext { RequestAborted = aborted.Token };
        http.Response.Body = new MemoryStream();

        TestLog.Act("the handler answers the refusal with the request's own token, as the framework calls it");
        var handled = await handler.TryHandleAsync(
            http, new BadHttpRequestException("Request body too large.", StatusCodes.Status413PayloadTooLarge), aborted.Token);

        TestLog.Assert("handled - the framework logs no failure of the handler - as 499, its refusal a Warning, no Error");
        handled.Should().BeTrue();
        http.Response.StatusCode.Should().Be(StatusCodes.Status499ClientClosedRequest);
        logger.Levels.Should().OnlyContain(level => level <= LogLevel.Warning);
    }

    [Test]
    public async Task UniqueViolation_ShouldReturn409_NotAnInternalError()
    {
        var (status, body) = await CallAsync("/unique-violation");

        status.Should().Be(HttpStatusCode.Conflict);
        body.GetProperty("errorCode").GetString().Should().Be("General.Conflict");
    }

    private sealed class FakeDbException(bool transient, string? sqlState = null) : DbException("database failure")
    {
        public override bool IsTransient => transient;

        public override string? SqlState => sqlState;
    }

    private sealed class ClassifiedOutage : Exception;

    private sealed class ClassifiedOutageClassifier : ITransientFailureClassifier
    {
        public bool IsTransient(Exception exception) => exception is ClassifiedOutage;
    }

    [Test]
    public async Task ARejection_ShouldLogItsReasonWithoutAStack_AndAFailureWithOne()
    {
        TestLog.Arrange("a handler in Production");
        var logger = new RecordingLogger<GlobalExceptionHandler>();
        var handler = new GlobalExceptionHandler(Options.Create(new DiagnosticsOptions()), logger, []);

        TestLog.Act("a rejection, then a failure");
        await handler.TryHandleAsync(NewContext(), new UnauthorizedAccessException("not yours"), CancellationToken.None);
        await handler.TryHandleAsync(NewContext(), new InvalidOperationException("a bug"), CancellationToken.None);

        TestLog.Assert("a Warning with the code and reason and no exception; an Error with the exception");
        logger.Entries[0].Level.Should().Be(LogLevel.Warning);
        logger.Entries[0].Exception.Should().BeNull();
        logger.Entries[0].Message.Should().Contain("General.Forbidden").And.Contain("not yours");
        logger.Entries[1].Level.Should().Be(LogLevel.Error);
        logger.Entries[1].Exception.Should().BeOfType<InvalidOperationException>();

        static DefaultHttpContext NewContext()
        {
            var http = new DefaultHttpContext();
            http.Response.Body = new MemoryStream();
            return http;
        }
    }

    [Test]
    // The value is the client's: a plain one, and one shaped like the framework's own message, which a greedy reading of
    // that message took for the parameter's name.
    [TestCase("what-the-client-typed", "what-the-client-typed")]
    [TestCase("a smuggled\" from \"x", "smuggled")]
    public async Task ABindingRejection_ShouldNameTheParameter_NotTheValueTheClientSent(string value, string clientText)
    {
        TestLog.Arrange("the platform pipeline, a route binding an id from the query, the handler's log recorded");
        var logger = new RecordingLogger<GlobalExceptionHandler>();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.AddPlatformTestLogging(typeof(GlobalExceptionHandler).FullName!);
        builder.Services.AddPlatformWeb();
        builder.Services.AddSingleton<ILogger<GlobalExceptionHandler>>(logger);
        await using var app = builder.Build();
        app.UsePlatformWeb();
        app.MapGet("/bind", (Guid id) => Results.Ok(id));
        await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

        TestLog.Act("a value that is no id, as a client might type anything into it");
        using var response = await client.GetAsync("/bind?id=" + Uri.EscapeDataString(value));

        TestLog.Assert("a 400 whose log line names the parameter and quotes nothing the client sent");
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var rejection = logger.Entries.Should().ContainSingle().Which;
        rejection.Message.Should().Contain("id").And.NotContain(clientText);
    }

    private sealed record LogEntry(LogLevel Level, Exception? Exception, string Message);

    private sealed class RecordingLogger<T> : ILogger<T>
    {
        public List<LogEntry> Entries { get; } = [];

        public IEnumerable<LogLevel> Levels => Entries.Select(entry => entry.Level);

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Entries.Add(new LogEntry(logLevel, exception, formatter(state, exception)));
    }

    [Test]
    public async Task FluentValidation_ShouldReturn400_WithAListOfFieldErrors()
    {
        var (status, body) = await CallAsync("/fluent-validation");

        status.Should().Be(HttpStatusCode.BadRequest);
        body.GetProperty("errorCode").GetString().Should().Be("General.Validation");
        var error = body.GetProperty("errors").EnumerateArray().Single();
        error.GetProperty("field").GetString().Should().Be("email", "the field is named the way the client sent it (camelCase)");
        error.GetProperty("code").GetString().Should().Be("Validation.NotEmpty", "a built-in validator maps to a stable code");
        error.GetProperty("message").GetString().Should().Be("Email is required");
    }

    [Test]
    public async Task FluentValidation_ShouldMapPathsCodesAndParams_ForTheFrontend()
    {
        var (_, body) = await CallAsync("/fluent-validation-rich");

        var errors = body.GetProperty("errors").EnumerateArray().ToList();
        errors.Should().HaveCount(3);

        errors[0].GetProperty("field").GetString().Should().Be("lines[2].options[0].quantity", "nested paths and indexers survive, each segment camelCased");
        errors[0].GetProperty("code").GetString().Should().Be("Validation.GreaterThanOrEqual");
        var parameters = errors[0].GetProperty("params");
        parameters.GetProperty("comparisonValue").GetInt32().Should().Be(0, "rule values travel for the localized message");
        parameters.TryGetProperty("propertyValue", out _).Should().BeFalse("the user's own input is never echoed back");
        parameters.TryGetProperty("propertyName", out _).Should().BeFalse();

        errors[1].GetProperty("field").GetString().Should().Be("shippingAddress");
        errors[1].GetProperty("code").GetString().Should().Be("Order.ShippingAddressRequired", "an explicit WithErrorCode is kept as-is");
        errors[1].GetProperty("params").ValueKind.Should().Be(JsonValueKind.Null);

        errors[2].GetProperty("field").ValueKind.Should().Be(JsonValueKind.Null, "a rule on the whole object names no field");
        errors[2].GetProperty("code").GetString().Should().Be("Validation.Predicate");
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
    public async Task UpstreamFailure_ShouldReturn502_NamingOnlyTheDependency()
    {
        var (status, body) = await CallAsync("/upstream");

        status.Should().Be(HttpStatusCode.BadGateway);
        body.GetProperty("errorCode").GetString().Should().Be("General.UpstreamFailure");
        body.GetProperty("params").GetProperty("dependency").GetString().Should().Be("email-provider");
        body.GetRawText().Should().NotContain("re_secret_123", "the dependency's own message never reaches the client");
    }

    [Test]
    public async Task Unhandled_ShouldReturn500_WithoutItsStack_UnlessTheDeploymentAsksForIt()
    {
        var (status, body) = await CallAsync("/boom");

        status.Should().Be(HttpStatusCode.InternalServerError);
        body.GetProperty("errorCode").GetString().Should().Be("General.Internal");
        body.TryGetProperty("stackTrace", out _).Should().BeFalse("a stack is shown only where the deployment says so");
    }

    [Test]
    public async Task Unhandled_WhereTheDeploymentShowsStacks_ShouldIncludeIt_WhateverTheEnvironmentsName()
    {
        var (status, body) = await CallAsync("/boom", stackTraces: true);

        status.Should().Be(HttpStatusCode.InternalServerError);
        body.TryGetProperty("stackTrace", out _).Should().BeTrue("Diagnostics:StackTraces shows it, in Production too");
    }
}
