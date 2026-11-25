using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Platform.Shared.Kernel;

namespace Platform.Shared.Security;

/// <summary>
/// Registration helpers for Platform.Shared.Security services.
/// </summary>
public static class SecurityServiceCollectionExtensions
{
    /// <summary>
    /// Registers IUserContext, ICurrentUserProvider, JWT auth with the settings of <see cref="PlatformAuthOptions"/>
    /// (the <c>Auth</c> section; an invalid or missing one stops the start), and the platform's authorization: a
    /// signed-in caller on every route that does not allow anonymous ones, the admin policy.
    /// </summary>
    public static IServiceCollection AddPlatformSecurity(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddHttpContextAccessor();
        services.AddSingleton<IUserContext, UserContext>();
        services.AddSingleton<ICurrentUserProvider>(sp => (UserContext)sp.GetRequiredService<IUserContext>());

        services.AddPlatformAuthentication(configuration);
        services.AddPlatformAuthorization();

        return services;
    }
}
