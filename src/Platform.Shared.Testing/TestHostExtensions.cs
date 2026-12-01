using Microsoft.AspNetCore.Hosting;

namespace Platform.Shared.Testing;

/// <summary>The start of a service's test host.</summary>
public static class TestHostExtensions
{
    /// <summary>The identity provider of a service's test host: a local address that is never called.</summary>
    public const string IdentityProviderAddress = "http://identity.localhost";

    /// <summary>
    /// The Testing environment, the run's database and Redis, no broker, an identity provider address that is never
    /// called, the API document published (a test reads it) and quiet logs. A fixture's own settings go after this call and
    /// override it.
    /// </summary>
    public static IWebHostBuilder UsePlatformTestHost(
        this IWebHostBuilder builder, string connectionString, string? redisConnectionString = null)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Default", connectionString);
        if (redisConnectionString is not null)
        {
            builder.UseSetting("ConnectionStrings:redis", redisConnectionString);
        }

        // Never the local broker: a running stack has one on localhost, and the test host would deliver its outbox there.
        builder.UseSetting("RabbitMQ:Host", TestBroker.UnreachableHost);

        // The token validation needs an identity provider (Auth:Authority, part of the deployment's environment). A local
        // name, so plain http is allowed; nothing calls it — a test signs in by request header.
        builder.UseSetting("Auth:Authority", IdentityProviderAddress);

        // The document every route's answers are checked against.
        builder.UseSetting("Diagnostics:ApiDocument", "true");

        // With no broker to reach, the bus's connection retries are expected noise.
        builder.ConfigureLogging(logging => logging.AddPlatformTestLogging("MassTransit"));
        return builder;
    }
}
