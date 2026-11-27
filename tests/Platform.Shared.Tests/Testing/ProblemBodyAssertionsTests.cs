using System.Net;
using System.Text;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using NUnit.Framework;
using NUnit.Framework.Internal;
using Platform.Shared.Testing;
using Platform.Shared.Web;

namespace Platform.Shared.Tests.Testing;

/// <summary>
/// An error answer is asserted by its status, its error code and its trace id: a status alone passed where the route
/// was missing — the platform's 404 for an unknown route is <c>General.NotFound</c>, not the domain's code — and a
/// list of answers names every one that is not the problem expected.
/// </summary>
[TestFixture]
public sealed class ProblemBodyAssertionsTests
{
    private const string OrderNotFound = "Order.NotFound";

    private WebApplication _app = null!;
    private HttpClient _client = null!;

    [OneTimeSetUp]
    public async Task StartAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.AddPlatformTestLogging(typeof(GlobalExceptionHandler).FullName!);
        builder.Services.AddPlatformJson();
        builder.Services.AddPlatformWeb();
        _app = builder.Build();
        _app.UsePlatformWeb();
        _app.MapGet("/orders/{id:int}", IResult (int id) =>
            throw new DomainException(OrderNotFound, $"No order {id}", kind: DomainErrorKind.NotFound));
        await _app.StartAsync();
        _client = _app.GetTestClient();
    }

    [OneTimeTearDown]
    public async Task StopAsync()
    {
        _client.Dispose();
        await _app.DisposeAsync();
    }

    [Test]
    public async Task TheDomainsNotFound_ShouldPass_AndGiveTheBody()
    {
        var body = await (await _client.GetAsync("/orders/7")).ShouldBeProblemAsync(HttpStatusCode.NotFound, OrderNotFound);

        body.GetProperty("status").GetInt32().Should().Be(404);
    }

    [Test]
    public async Task ARouteThatDoesNotExist_ShouldFail_ItsNotFoundIsNotTheDomains()
    {
        var answer = await _client.GetAsync("/ordres/7");

        var failure = await FailureOfAsync(() => answer.ShouldBeProblemAsync(HttpStatusCode.NotFound, OrderNotFound));

        failure.Message.Should().Contain("404 General.NotFound").And.Contain(OrderNotFound);
    }

    [Test]
    public async Task AnotherStatus_ShouldFail()
    {
        using var answer = Answer(HttpStatusCode.Conflict, $$"""{ "errorCode": "{{OrderNotFound}}", "traceId": "4bf92f35" }""");

        var failure = await FailureOfAsync(() => answer.ShouldBeProblemAsync(HttpStatusCode.NotFound, OrderNotFound));

        failure.Message.Should().Contain($"409 {OrderNotFound}");
    }

    [Test]
    public async Task AProblemWithoutATraceId_ShouldFail()
    {
        using var answer = Answer(HttpStatusCode.NotFound, $$"""{ "errorCode": "{{OrderNotFound}}" }""");

        var failure = await FailureOfAsync(() => answer.ShouldBeProblemAsync(HttpStatusCode.NotFound, OrderNotFound));

        failure.Message.Should().Contain("without a trace id");
    }

    [TestCase("")]
    [TestCase("<html>Not Found</html>")]
    [TestCase("""["Order.NotFound"]""")]
    public async Task AnAnswerWithoutAProblemBody_ShouldFail(string body)
    {
        using var answer = Answer(HttpStatusCode.NotFound, body);

        var failure = await FailureOfAsync(() => answer.ShouldBeProblemAsync(HttpStatusCode.NotFound, OrderNotFound));

        failure.Message.Should().Contain("404 without an error code");
    }

    [Test]
    public async Task Answers_AllTheProblem_ShouldPass()
    {
        HttpResponseMessage[] answers = [await _client.GetAsync("/orders/1"), await _client.GetAsync("/orders/2")];

        await FluentActions.Awaiting(() => answers.ShouldAllBeProblemsAsync(HttpStatusCode.NotFound, OrderNotFound))
            .Should().NotThrowAsync();
    }

    [Test]
    public async Task Answers_ShouldNameEveryOneThatIsNotTheProblem()
    {
        HttpResponseMessage[] answers =
        [
            await _client.GetAsync("/orders/1"),
            await _client.GetAsync("/ordres/1"),
            await _client.DeleteAsync("/orders/1"),
        ];

        var failure = await FailureOfAsync(() => answers.ShouldAllBeProblemsAsync(HttpStatusCode.NotFound, OrderNotFound));

        failure.Message.Should().Contain("found 2")
            .And.Contain("GET /ordres/1: it answered 404 General.NotFound")
            .And.Contain("DELETE /orders/1: it answered 405 General.MethodNotAllowed")
            .And.NotContain("GET /orders/1:");
    }

    private static HttpResponseMessage Answer(HttpStatusCode status, string body) => new(status)
    {
        Content = new StringContent(body, Encoding.UTF8, "application/problem+json"),
        RequestMessage = new HttpRequestMessage(HttpMethod.Get, "http://localhost/orders/7")
    };

    // NUnit records a failed assertion in the running test's result as well as throwing it, so catching the exception
    // would still fail this test; an isolated context keeps the record from it — what Assert.Throws does for a
    // synchronous delegate, and Assert.ThrowsAsync does not.
    private static async Task<AssertionException> FailureOfAsync(Func<Task> assertion)
    {
        using (new TestExecutionContext.IsolatedContext())
        {
            try
            {
                await assertion();
            }
            catch (AssertionException failure)
            {
                return failure;
            }
        }

        throw new AssertionException("Expected the assertion to fail, but it passed.");
    }
}
