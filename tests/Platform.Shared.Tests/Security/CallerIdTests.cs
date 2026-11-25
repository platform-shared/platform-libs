using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Platform.Shared.Kernel.Primitives;
using Platform.Shared.Security;
using Platform.Shared.Web;

namespace Platform.Shared.Tests.Security;

/// <summary>
/// The one reading of the caller's account id: the token's subject — under either name a token handler gives it — as
/// a <see cref="Guid"/>, or a refusal as unauthenticated, which the platform answers with a 401 and its body.
/// </summary>
[TestFixture]
public sealed class CallerIdTests
{
    private const string SubjectHeader = "X-Subject";

    private static readonly Guid Account = Guid.CreateVersion7();

    private WebApplication _app = null!;

    [OneTimeSetUp]
    public async Task OneTimeSetUp()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddPlatformJson();
        builder.Services.AddPlatformWeb();
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddSingleton<IUserContext, UserContext>();

        _app = builder.Build();
        _app.UsePlatformWeb();
        // The caller a token handler would have read: its subject is the header's value.
        _app.Use((http, next) =>
        {
            if (http.Request.Headers.TryGetValue(SubjectHeader, out var subject))
            {
                http.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", subject.ToString())], "Test"));
            }

            return next(http);
        });
        _app.MapGet("/me", (IUserContext caller) => Results.Ok(caller.RequireUserId()));
        await _app.StartAsync();
    }

    [OneTimeTearDown]
    public async Task OneTimeTearDown() => await _app.DisposeAsync();

    private static UserContext For(params Claim[] claims) => new(new HttpContextAccessor
    {
        HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "Test")) }
    });

    [Test]
    public void ATokensSubject_ShouldBeTheCallersId() =>
        For(new Claim("sub", Account.ToString())).RequireUserId().Should().Be(Account);

    [Test]
    public void ASubjectTheTokenHandlerRenamed_ShouldBeReadToo() =>
        For(new Claim(ClaimTypes.NameIdentifier, Account.ToString())).RequireUserId().Should().Be(Account);

    [TestCase("not-an-id")]
    [TestCase("00000000-0000-0000-0000-000000000000")]
    public void ASubjectThatIsNoAccountId_ShouldRefuseTheCallerAsUnauthenticated(string subject) =>
        FluentActions.Invoking(() => For(new Claim("sub", subject)).RequireUserId())
            .Should().Throw<DomainException>()
            .Which.Kind.Should().Be(DomainErrorKind.Unauthorized);

    [Test]
    public void NoSubject_ShouldRefuseTheCallerAsUnauthenticated() =>
        FluentActions.Invoking(() => new UserContext(new HttpContextAccessor()).RequireUserId())
            .Should().Throw<DomainException>()
            .Which.Kind.Should().Be(DomainErrorKind.Unauthorized);

    [Test]
    public async Task ARoute_ShouldGetTheCallersId()
    {
        var client = _app.GetTestClient();
        client.DefaultRequestHeaders.Add(SubjectHeader, Account.ToString());

        var id = await client.GetFromJsonAsync<Guid>("/me");

        id.Should().Be(Account);
    }

    [Test]
    public async Task ARoute_ForATokenThatNamesNoAccount_ShouldAnswer401_WithThePlatformsBody()
    {
        var client = _app.GetTestClient();
        client.DefaultRequestHeaders.Add(SubjectHeader, "not-an-id");

        var response = await client.GetAsync("/me");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("errorCode").GetString().Should().Be(UserContext.UnauthenticatedErrorCode);
    }
}
