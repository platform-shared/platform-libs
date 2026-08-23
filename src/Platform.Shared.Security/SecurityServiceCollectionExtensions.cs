using Microsoft.Extensions.DependencyInjection;
using Platform.Shared.Kernel;

namespace Platform.Shared.Security;

/// <summary>
/// Registration helpers for Platform.Shared.Security services.
/// </summary>
public static class SecurityServiceCollectionExtensions
{
    /// <summary>
    /// Registers IUserContext, ICurrentUserProvider (same instance), and auth services.
    /// </summary>
    /// <summary>
    /// Registers IUserContext, ICurrentUserProvider, JWT auth, and admin authorization.
    /// </summary>
    public static IServiceCollection AddPlatformSecurity(
        this IServiceCollection services,
        string authority,
        string audience)
    {
        services.AddHttpContextAccessor();
        services.AddSingleton<IUserContext, UserContext>();
        services.AddSingleton<ICurrentUserProvider>(sp => (UserContext)sp.GetRequiredService<IUserContext>());

        services.AddPlatformAuthentication(authority, audience);
        services.AddPlatformAuthorization();

        return services;
    }
}
