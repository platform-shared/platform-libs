using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using FluentAssertions;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using NUnit.Framework;
using Platform.Shared.Security;

namespace Platform.Shared.Tests.Security;

/// <summary>
/// A service refuses an access token once it has expired — past a small allowance for clocks that drift, not the five
/// minutes JwtBearer allows by default, which would let a banned account's token in for twice its lifetime. The
/// registration is the services' own (<c>AddPlatformSecurity</c>); the identity provider's key and issuer are given to it
/// directly, so no discovery is fetched.
/// </summary>
[TestFixture]
public sealed class TokenLifetimeTests
{
    private const string Issuer = "http://localhost:5100/";
    private const string Audience = "platform";

    private readonly RsaSecurityKey _key = new(RSA.Create(2048)) { KeyId = "token-lifetime-tests" };
    private WebApplication _app = null!;

    [OneTimeSetUp]
    public async Task OneTimeSetUp()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Auth:Authority"] = Issuer,
            ["Auth:Audience"] = Audience
        });
        builder.Services.AddPlatformSecurity(builder.Configuration);
        builder.Services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
        {
            // The handler reads the provider through its configuration manager, which JwtBearer has already made from
            // the authority by now: the test's own replaces it.
            var configuration = new OpenIdConnectConfiguration { Issuer = Issuer };
            configuration.SigningKeys.Add(_key);
            options.Configuration = configuration;
            options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(configuration);
        });

        _app = builder.Build();
        _app.UseAuthentication();
        _app.UseAuthorization();
        _app.MapGet("/protected", () => Results.Ok());
        await _app.StartAsync();
    }

    [OneTimeTearDown]
    public async Task OneTimeTearDown()
    {
        await _app.DisposeAsync();
        _key.Rsa.Dispose();
    }

    [Test]
    public async Task ATokenThatExpiredAMinuteAgo_ShouldBeRefused()
    {
        var response = await CallWithTokenExpiringAt(TimeProvider.System.GetUtcNow().AddMinutes(-1));

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Test]
    public async Task ATokenWithinItsLifetime_ShouldBeServed()
    {
        var response = await CallWithTokenExpiringAt(TimeProvider.System.GetUtcNow().AddMinutes(1));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private Task<HttpResponseMessage> CallWithTokenExpiringAt(DateTimeOffset expires)
    {
        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = Audience,
            Subject = new ClaimsIdentity([new Claim("sub", Guid.CreateVersion7().ToString())]),
            NotBefore = expires.AddMinutes(-5).UtcDateTime,
            IssuedAt = expires.AddMinutes(-5).UtcDateTime,
            Expires = expires.UtcDateTime,
            SigningCredentials = new SigningCredentials(_key, SecurityAlgorithms.RsaSha256)
        });

        var client = _app.GetTestClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client.GetAsync("/protected");
    }
}
