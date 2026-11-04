using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace Platform.Shared.Infrastructure.Persistence;

/// <summary>
/// A lock by key for the current transaction, for "find or create": two requests for one key at once (two users open
/// the same record at once, a double submit) would both find nothing and both insert. With the lock taken before the lookup, the
/// second waits for the first to commit and then finds what it created. A unique index stays the guarantee on every
/// path; the lock only turns the loser's conflict into a short wait.
/// </summary>
public static class TransactionLockExtensions
{
    /// <summary>
    /// Takes PostgreSQL's transaction-level advisory lock on <paramref name="key"/> (its 64-bit hash,
    /// <c>hashtextextended</c>): another transaction asking for the same key waits until this one commits or rolls
    /// back, and other keys do not wait. Name the key after what it guards (<c>orders:customer:{id}</c>), so two purposes
    /// never share one. Needs an open transaction — a command runs in one (<c>SaveChangesBehavior</c> opens it before
    /// the handler); outside one the lock would end with its own statement, so that is refused. An advisory lock is a
    /// PostgreSQL function EF Core has no form for.
    /// </summary>
    public static async Task LockForTransactionAsync(
        this DatabaseFacade database, string key, CancellationToken cancellationToken = default)
    {
        if (database.CurrentTransaction is null)
        {
            throw new InvalidOperationException(
                "A transaction lock needs an open transaction: outside one it is released as soon as it is taken.");
        }

        await database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", cancellationToken);
    }
}
