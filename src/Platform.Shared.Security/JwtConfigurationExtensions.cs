using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Platform.Shared.Kernel.Hosting;

namespace Platform.Shared.Security;

/// <summary>The two halves of <c>AddPlatformSecurity</c>, for a host that composes its own.</summary>
public static class JwtConfigurationExtensions
{
    /// <summary>
    /// Adds standard JWT Bearer authentication with Issuer/Audience/Lifetime validation, against the identity
    /// provider and audience of <see cref="PlatformAuthOptions"/> (the <c>Auth</c> section, checked at start).
    /// </summary>
    public static IServiceCollection AddPlatformAuthentication(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        const string section = PlatformAuthOptions.SectionName;
        services.AddOptions<PlatformAuthOptions>()
            .Bind(configuration.GetSection(section))
            .Validate(
                o => Uri.TryCreate(o.Authority, UriKind.Absolute, out var url) && (url.Scheme == Uri.UriSchemeHttp || url.Scheme == Uri.UriSchemeHttps),
                $"{section}:{nameof(PlatformAuthOptions.Authority)} must be an absolute http(s) address.")
            .Validate(
                o => !Uri.TryCreate(o.Authority, UriKind.Absolute, out var url) || PublicAddress.IsAllowed(url),
                $"{section}:{nameof(PlatformAuthOptions.Authority)} must be {PublicAddress.Requirement}.")
            .Validate(
                o => !string.IsNullOrWhiteSpace(o.Audience),
                $"{section}:{nameof(PlatformAuthOptions.Audience)} is required.")
            .ValidateOnStart();

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IOptions<PlatformAuthOptions>>((options, settings) =>
            {
                var auth = settings.Value;
                options.Authority = auth.Authority;
                options.Audience = auth.Audience;
                // A local identity provider runs without TLS; any other is reached over https only.
                options.RequireHttpsMetadata = new Uri(auth.Authority).Scheme == Uri.UriSchemeHttps;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidateAudience = true,
                    ValidateLifetime = true,
                    ClockSkew = PlatformAuthOptions.ClockSkew,
                    ValidateIssuerSigningKey = true,
                    NameClaimType = "sub",
                    RoleClaimType = "role"
                };
            });

        return services;
    }

    /// <summary>
    /// Adds the platform's authorization: every endpoint that declares no access of its own requires a signed-in caller
    /// (the fallback policy), so a route opens to anyone only by saying so (<c>AllowAnonymous()</c>); and the policies
    /// named by <see cref="PlatformPolicies"/> — the admin policy requires the admin scope. A host with a scheme of its
    /// own (a BFF's session) sets its own fallback after this call.
    /// </summary>
    public static IServiceCollection AddPlatformAuthorization(
        this IServiceCollection services)
    {
        services.AddAuthorization(options =>
        {
            options.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
            options.AddPolicy(PlatformPolicies.Admin, policy =>
                policy.Requirements.Add(new PlatformAdminRequirement()));
        });

        services.AddSingleton<IAuthorizationHandler, PlatformAdminAuthorizationHandler>();

        return services;
    }
}
