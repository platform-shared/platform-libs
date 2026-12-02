using Testcontainers.PostgreSql;
using Testcontainers.Redis;

namespace Platform.Shared.Testing;

/// <summary>
/// The containers a service's tests run on: its PostgreSQL, created as the platform's, and, if it uses one, a Redis.
/// </summary>
public sealed class ServiceTestContainers(PostgreSqlContainer postgres, RedisContainer? redis) : IAsyncDisposable
{
    /// <summary>The service's database, as <c>ConnectionStrings:Default</c> takes it.</summary>
    public string ConnectionString => postgres.GetConnectionString();

    /// <summary>Null when started without Redis.</summary>
    public string? RedisConnectionString => redis?.GetConnectionString();

    /// <summary>Starts them; the database is named <paramref name="database"/>, its user <c>{database}_user</c>.</summary>
    public static async Task<ServiceTestContainers> StartAsync(string database, bool withRedis = true)
    {
        var postgres = TestPostgres.Builder()
            .WithDatabase(database)
            .WithUsername($"{database}_user")
            .WithPassword("test")
            .Build();
        var redis = withRedis ? new RedisBuilder(TestImages.Redis).Build() : null;

        await Task.WhenAll(postgres.StartAsync(), redis?.StartAsync() ?? Task.CompletedTask);
        return new ServiceTestContainers(postgres, redis);
    }

    /// <summary>Stops and removes the containers.</summary>
    public async ValueTask DisposeAsync()
    {
        await postgres.DisposeAsync();
        if (redis is not null)
        {
            await redis.DisposeAsync();
        }
    }
}
