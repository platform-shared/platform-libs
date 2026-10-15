using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;

namespace Platform.Shared.Security;

/// <summary>
/// Extension methods for JWT Bearer authentication configuration.
/// </summary>
public static class JwtConfigurationExtensions
{
    /// <summary>
    /// Adds standard JWT Bearer authentication with Issuer/Audience/Lifetime validation.
    /// </summary>
    /// <param name="requireHttpsMetadata">
    /// When true, the authority/metadata address must use HTTPS. Set false for local
    /// development (identity on http://localhost). Defaults to true (secure).
    /// </param>
    public static IServiceCollection AddPlatformAuthentication(
        this IServiceCollection services,
        string authority,
        string audience,
        bool requireHttpsMetadata = true)
    {
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(options =>
            {
                options.Authority = authority;
                options.Audience = audience;
                options.RequireHttpsMetadata = requireHttpsMetadata;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidateAudience = true,
                    ValidateLifetime = true,
                    ValidateIssuerSigningKey = true,
                    NameClaimType = "sub",
                    RoleClaimType = "role"
                };
            });

        return services;
    }

    /// <summary>
    /// Adds platform authorization policies, including the admin scope policy.
    /// </summary>
    /// <summary>
    /// Adds platform authorization policies including platform.admin scope policy.
    /// </summary>
    public static IServiceCollection AddPlatformAuthorization(
        this IServiceCollection services)
    {
        services.AddAuthorization(options =>
        {
            options.AddPolicy("platform.admin", policy =>
                policy.Requirements.Add(new PlatformAdminRequirement()));
        });

        services.AddSingleton<IAuthorizationHandler, PlatformAdminAuthorizationHandler>();

        return services;
    }
}
