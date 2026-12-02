using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Platform.Shared.Testing;

/// <summary>
/// Sign-in by request header for a service's test host: the real authorization runs on a principal the test names,
/// with no identity provider.
/// </summary>
public static class TestAuthentication
{
    /// <summary>The scheme's name, the default one of a test host that adds it.</summary>
    public const string SchemeName = "Test";

    private const string SubjectHeader = "X-Test-Sub";
    private const string ScopeHeader = "X-Test-Scope";

    /// <summary>Makes it the default scheme; goes in <c>ConfigureTestServices</c>, after the application's own registrations.</summary>
    public static IServiceCollection AddPlatformTestAuthentication(this IServiceCollection services)
    {
        services.AddAuthentication(SchemeName)
            .AddScheme<AuthenticationSchemeOptions, HeaderAuthenticationHandler>(SchemeName, _ => { });

        services.PostConfigure<AuthenticationOptions>(options =>
        {
            options.DefaultScheme = SchemeName;
            options.DefaultAuthenticateScheme = SchemeName;
            options.DefaultChallengeScheme = SchemeName;
            options.DefaultForbidScheme = SchemeName;
        });

        return services;
    }

    /// <summary>Every request of the client is this user's, with these space-delimited scopes.</summary>
    public static HttpClient SignedInAs(this HttpClient client, Guid userId, string? scopes = null)
    {
        client.DefaultRequestHeaders.Add(SubjectHeader, userId.ToString());
        if (scopes is not null)
        {
            client.DefaultRequestHeaders.Add(ScopeHeader, scopes);
        }

        return client;
    }

    private sealed class HeaderAuthenticationHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue(SubjectHeader, out var subject) || string.IsNullOrWhiteSpace(subject))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            var claims = new List<Claim> { new("sub", subject.ToString()) };
            if (Request.Headers.TryGetValue(ScopeHeader, out var scopes) && !string.IsNullOrWhiteSpace(scopes))
            {
                claims.Add(new Claim("scope", scopes.ToString()));
            }

            var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, SchemeName));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName)));
        }
    }
}
