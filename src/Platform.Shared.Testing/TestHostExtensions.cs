using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;

namespace Platform.Shared.Testing;

/// <summary>The start of a service's test host.</summary>
public static class TestHostExtensions
{
    /// <summary>
    /// The Testing environment, the run's database and Redis, no broker and quiet logs. A fixture's own settings go
    /// after this call and override it.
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

        // With no broker to reach, the bus's connection retries are expected noise.
        builder.ConfigureLogging(logging => logging.AddPlatformTestLogging("MassTransit"));
        return builder;
    }
}
