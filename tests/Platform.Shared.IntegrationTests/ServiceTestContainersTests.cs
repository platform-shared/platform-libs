using FluentAssertions;
using Npgsql;
using NUnit.Framework;
using Platform.Shared.Testing;
using StackExchange.Redis;

namespace Platform.Shared.IntegrationTests;

[TestFixture]
public sealed class ServiceTestContainersTests
{
    [Test]
    public async Task StartAsync_ShouldGiveTheServiceItsDatabase_AndARedis()
    {
        await using var containers = await ServiceTestContainers.StartAsync("sample_service");

        await using var connection = new NpgsqlConnection(containers.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("SELECT current_database() || ' ' || current_user", connection);
        (await command.ExecuteScalarAsync()).Should().Be("sample_service sample_service_user");

        await using var redis = await ConnectionMultiplexer.ConnectAsync(containers.RedisConnectionString!);
        (await redis.GetDatabase().PingAsync()).Should().BeGreaterThan(TimeSpan.Zero);
    }

    [Test]
    public async Task StartAsync_WithoutRedis_ShouldNameNone()
    {
        await using var containers = await ServiceTestContainers.StartAsync("sample_service", withRedis: false);

        containers.RedisConnectionString.Should().BeNull();
    }
}
