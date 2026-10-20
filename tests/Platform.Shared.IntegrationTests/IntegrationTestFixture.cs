using Microsoft.EntityFrameworkCore;
using NUnit.Framework;
using Testcontainers.PostgreSql;

namespace Platform.Shared.IntegrationTests;

/// <summary>
/// Starts a single real PostgreSQL container for the whole assembly and creates the
/// test schema once. Interceptor tests build their own DbContext (with the specific
/// interceptor under test) against this shared connection, using unique ids per test.
/// </summary>
[SetUpFixture]
public sealed class IntegrationTestFixture
{
    private static PostgreSqlContainer _container = null!;

    public static string ConnectionString { get; private set; } = null!;

    [OneTimeSetUp]
    public async Task OneTimeSetUp()
    {
        _container = new PostgreSqlBuilder("postgres:16-alpine").Build();
        await _container.StartAsync();
        ConnectionString = _container.GetConnectionString();

        await using var ctx = TestDb.Create(ConnectionString);
        await ctx.Database.EnsureCreatedAsync();
    }

    [OneTimeTearDown]
    public async Task OneTimeTearDown()
    {
        if (_container is not null)
        {
            await _container.DisposeAsync();
        }
    }
}
