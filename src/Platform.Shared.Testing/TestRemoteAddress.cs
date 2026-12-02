using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace Platform.Shared.Testing;

/// <summary>
/// The address a test host's every request comes from — an edge proxy's, say, which the host trusts in
/// <c>ForwardedHeaders</c>. A test server has no network connection of its own, so the address is set on the
/// connection before anything else of the host runs.
/// </summary>
public static class TestRemoteAddress
{
    /// <summary>
    /// Every request of the test host from <paramref name="address"/> — needed by a host whose anonymous requests reach
    /// <c>/api</c>, whose limits are kept per client network.
    /// </summary>
    public static IServiceCollection AddPlatformTestRemoteAddress(this IServiceCollection services, IPAddress address) =>
        services.AddSingleton<IStartupFilter>(new FromAddress(address));

    private sealed class FromAddress(IPAddress address) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, nextMiddleware) =>
            {
                context.Connection.RemoteIpAddress = address;
                return nextMiddleware(context);
            });
            next(app);
        };
    }
}
