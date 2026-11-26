using FluentAssertions;
using MediatR;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using NUnit.Framework;
using Platform.Shared.Infrastructure.Behaviors;
using Platform.Shared.Infrastructure.Persistence;
using Platform.Shared.Kernel.Abstractions;
using Platform.Shared.Testing;

namespace Platform.Shared.IntegrationTests;

/// <summary>
/// The transaction lock by key against a real PostgreSQL database: a second transaction with the same key waits for the
/// first one's commit, another key does not wait, a command holds the lock until it commits, and without a transaction
/// the lock is refused.
/// </summary>
[TestFixture]
public sealed class TransactionLockTests
{
    private static readonly TimeSpan Blocked = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan Released = TimeSpan.FromSeconds(10);

    private static string Conn => IntegrationTestFixture.ConnectionString;

    [Test]
    public async Task ASecondTransactionWithTheSameKey_ShouldWaitUntilTheFirstCommits()
    {
        var key = NewKey();
        await using var first = TestDb.Create(Conn);
        await using var second = TestDb.Create(Conn);

        TestLog.Arrange("the first transaction holds the key");
        await using var firstTransaction = await first.Database.BeginTransactionAsync();
        await first.Database.LockForTransactionAsync(key);

        TestLog.Act("a second transaction asks for the same key");
        await using var secondTransaction = await second.Database.BeginTransactionAsync();
        var waiting = second.Database.LockForTransactionAsync(key);

        TestLog.Assert("it waits while the first is open and gets the lock once the first commits");
        // The wait is bounded and its timer cancelled once it is over (CA2027).
        using (var blocked = new CancellationTokenSource())
        {
            (await Task.WhenAny(waiting, Task.Delay(Blocked, blocked.Token))).Should().NotBeSameAs(waiting, "the first transaction still holds the key");
            await blocked.CancelAsync();
        }
        await firstTransaction.CommitAsync();
        await waiting.WaitAsync(Released);
        await secondTransaction.CommitAsync();
    }

    [Test]
    public async Task AnotherKey_ShouldNotWait()
    {
        await using var first = TestDb.Create(Conn);
        await using var second = TestDb.Create(Conn);
        await using var firstTransaction = await first.Database.BeginTransactionAsync();
        await first.Database.LockForTransactionAsync(NewKey());
        await using var secondTransaction = await second.Database.BeginTransactionAsync();

        var other = second.Database.LockForTransactionAsync(NewKey());

        using var released = new CancellationTokenSource();
        (await Task.WhenAny(other, Task.Delay(Released, released.Token))).Should().BeSameAs(other, "keys that differ never wait for each other");
        await released.CancelAsync();
    }

    [Test]
    public async Task InsideACommand_TheLockShouldBeHeldUntilTheCommandCommits()
    {
        var key = NewKey();
        var heldDuringTheCommand = false;

        TestLog.Act("a command's handler takes the lock — the command's own transaction is already open");
        await using (var ctx = TestDb.Create(Conn))
        {
            await new SaveChangesBehavior<LockingCommand, Unit>(ctx, NullLogger<SaveChangesBehavior<LockingCommand, Unit>>.Instance)
                .Handle(new LockingCommand(), async () =>
                {
                    await ctx.Database.LockForTransactionAsync(key);
                    heldDuringTheCommand = !await TryTakeElsewhereAsync(key);
                    return Unit.Value;
                }, CancellationToken.None);
        }

        TestLog.Assert("another session cannot take the key while the command runs, and can once it has committed");
        heldDuringTheCommand.Should().BeTrue();
        (await TryTakeElsewhereAsync(key)).Should().BeTrue();
    }

    [Test]
    public async Task OutsideATransaction_ShouldBeRefused()
    {
        await using var ctx = TestDb.Create(Conn);

        var take = () => ctx.Database.LockForTransactionAsync(NewKey());

        await take.Should().ThrowAsync<InvalidOperationException>();
    }

    private static string NewKey() => $"test:{Guid.CreateVersion7()}";

    /// <summary>Tries the key from another session, outside the pool, so the lock goes with the closed connection.</summary>
    private static async Task<bool> TryTakeElsewhereAsync(string key)
    {
        var unpooled = new NpgsqlConnectionStringBuilder(Conn) { Pooling = false };
        await using var connection = new NpgsqlConnection(unpooled.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("SELECT pg_try_advisory_lock(hashtextextended(@key, 0))", connection);
        command.Parameters.AddWithValue("key", key);
        return await command.ExecuteScalarAsync() is true;
    }

    private sealed record LockingCommand : ICommand<Unit>;
}
