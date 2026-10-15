using Microsoft.Extensions.DependencyInjection;
using Platform.Shared.Kernel;

namespace Platform.Shared.Security;

/// <summary>
/// Registration helpers for Platform.Shared.Security services.
/// </summary>
public static class SecurityServiceCollectionExtensions
{
    /// <summary>
    /// Registers IUserContext, ICurrentUserProvider, JWT auth, and admin authorization.
    /// </summary>
    /// <param name="requireHttpsMetadata">
    /// When true, the authority/metadata address must use HTTPS. Set false for local
    /// development (identity on http://localhost). Defaults to true (secure).
    /// </param>
    public static IServiceCollection AddPlatformSecurity(
        this IServiceCollection services,
        string authority,
        string audience,
        bool requireHttpsMetadata = true)
    {
        services.AddHttpContextAccessor();
        services.AddSingleton<IUserContext, UserContext>();
        services.AddSingleton<ICurrentUserProvider>(sp => (UserContext)sp.GetRequiredService<IUserContext>());

        services.AddPlatformAuthentication(authority, audience, requireHttpsMetadata);
        services.AddPlatformAuthorization();

        return services;
    }
}
