using FluentAssertions;
using Npgsql;
using NUnit.Framework;
using Platform.Shared.Testing;

namespace Platform.Shared.IntegrationTests;

/// <summary>
/// The test PostgreSQL is the platform's (<see cref="TestPostgres"/>): the pinned version, and UTF-8 said explicitly —
/// checked on the database the whole suite runs on.
/// </summary>
[TestFixture]
public sealed class TestImagesTests
{
    [Test]
    public async Task TheTestDatabase_ShouldRunThePinnedVersion_InUtf8()
    {
        await using var connection = new NpgsqlConnection(IntegrationTestFixture.ConnectionString);
        await connection.OpenAsync();

        // Server settings, read with SHOW: there is no other way to ask for them.
        (await ShowAsync(connection, "server_encoding")).Should().Be("UTF8");
        (await ShowAsync(connection, "server_version")).Should().StartWith(TestImages.Postgres.Split(':')[1] + " ");
    }

    private static async Task<string> ShowAsync(NpgsqlConnection connection, string setting)
    {
        await using var command = new NpgsqlCommand("SHOW " + setting, connection);
        return (string)(await command.ExecuteScalarAsync())!;
    }
}
