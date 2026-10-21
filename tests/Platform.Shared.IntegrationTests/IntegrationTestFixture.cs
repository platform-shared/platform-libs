using Microsoft.EntityFrameworkCore;
using NUnit.Framework;
using Testcontainers.PostgreSql;
using Testcontainers.Redis;

namespace Platform.Shared.IntegrationTests;

/// <summary>
/// Starts one real PostgreSQL container and one real Redis container for the whole
/// assembly and creates the test schema once. Interceptor tests build their own
/// DbContext (with the specific interceptor under test) against the shared Postgres
/// connection; caching tests use the shared Redis connection. Unique ids/keys per test.
/// </summary>
[SetUpFixture]
public sealed class IntegrationTestFixture
{
    private static PostgreSqlContainer _postgres = null!;
    private static RedisContainer _redis = null!;

    public static string ConnectionString { get; private set; } = null!;

    public static string RedisConnectionString { get; private set; } = null!;

    [OneTimeSetUp]
    public async Task OneTimeSetUp()
    {
        _postgres = new PostgreSqlBuilder("postgres:16-alpine").Build();
        _redis = new RedisBuilder("redis:7-alpine").Build();
        await Task.WhenAll(_postgres.StartAsync(), _redis.StartAsync());
        ConnectionString = _postgres.GetConnectionString();
        RedisConnectionString = _redis.GetConnectionString();

        await using var ctx = TestDb.Create(ConnectionString);
        await ctx.Database.EnsureCreatedAsync();
    }

    [OneTimeTearDown]
    public async Task OneTimeTearDown()
    {
        if (_postgres is not null)
        {
            await _postgres.DisposeAsync();
        }

        if (_redis is not null)
        {
            await _redis.DisposeAsync();
        }
    }
}
