using System.Data.Common;
using FluentAssertions;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;
using NUnit.Framework;
using Platform.Shared.Infrastructure.Persistence;
using Platform.Shared.Testing;

namespace Platform.Shared.IntegrationTests;

/// <summary>
/// The migrations run under a session-level advisory lock, so instances starting together do not migrate at once. A
/// session lock belongs to one connection: taken on one pooled connection and released on another, it stays with the
/// first, and every later start waits for it until its command times out. That happens as soon as anything else in the
/// process takes a pooled connection between the lock and its release — a host's background services start while its
/// startup code still runs (a test host, a busy instance).
/// </summary>
[TestFixture]
public sealed class MigrationLockTests
{
    private const long LockId = 42_000_901;

    [Test]
    public async Task Migrating_ShouldReleaseItsLock_WhileThePoolIsBusy()
    {
        TestLog.Arrange("a pool of its own, and something taking the connection the lock leaves, the moment it leaves it");
        var connectionString = new NpgsqlConnectionStringBuilder(IntegrationTestFixture.ConnectionString)
        {
            ApplicationName = "migration-lock-test",
        }.ConnectionString;
        var busyPool = new BusyPool(connectionString);

        try
        {
            TestLog.Act("migrate under the lock");
            await using (var db = TestDb.Create(connectionString, busyPool))
            {
                db.Database.MigrateWithAdvisoryLock(LockId);
            }

            TestLog.Assert("no session holds the lock any more");
            (await HoldersAsync(LockId)).Should().Be(0, "a lock left on another session blocks every later start");
        }
        finally
        {
            busyPool.Dispose();
        }
    }

    /// <summary>
    /// The sessions holding an advisory lock on a 64-bit key (PostgreSQL shows its high and low halves as
    /// <c>classid</c> and <c>objid</c>), read on a connection outside the pool under test. A system view: no EF form.
    /// </summary>
    private static async Task<long> HoldersAsync(long lockId)
    {
        var builder = new NpgsqlConnectionStringBuilder(IntegrationTestFixture.ConnectionString) { Pooling = false };
        await using var connection = new NpgsqlConnection(builder.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "SELECT count(*) FROM pg_locks WHERE locktype = 'advisory' AND granted"
            + " AND classid::bigint = @high AND objid::bigint = @low AND objsubid = 1",
            connection);
        command.Parameters.AddWithValue("high", lockId >> 32);
        command.Parameters.AddWithValue("low", lockId & 0xFFFF_FFFF);
        return (long)(await command.ExecuteScalarAsync())!;
    }

    /// <summary>
    /// Once the lock is taken, the first connection the context gives back to the pool is taken at once and kept open —
    /// what a host's background service does in the middle of its startup.
    /// </summary>
    private sealed class BusyPool(string connectionString) : IDbCommandInterceptor, IDbConnectionInterceptor, IDisposable
    {
        private bool _locked;
        private NpgsqlConnection? _taken;

        public int NonQueryExecuted(DbCommand command, CommandExecutedEventData eventData, int result)
        {
            if (command.CommandText.Contains("pg_advisory_lock", StringComparison.Ordinal))
            {
                _locked = true;
            }

            return result;
        }

        public void ConnectionClosed(DbConnection connection, ConnectionEndEventData eventData)
        {
            if (!_locked || _taken is not null)
            {
                return;
            }

            _taken = new NpgsqlConnection(connectionString);
            _taken.Open();
        }

        public void Dispose() => _taken?.Dispose();
    }
}
