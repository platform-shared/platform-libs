using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Platform.Shared.Kernel;

namespace Platform.Shared.Infrastructure.Persistence;

/// <summary>
/// Converts entity deletion into a soft delete for entities implementing ISoftDeletable.
/// Instead of deleting the row, sets IsDeleted = true and DeletedAtUtc.
/// </summary>
public sealed class SoftDeleteInterceptor(TimeProvider time) : SaveChangesInterceptor
{
    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken ct = default)
    {
        if (eventData.Context is null)
        {
            return base.SavingChangesAsync(eventData, result, ct);
        }

        foreach (var entry in eventData.Context.ChangeTracker.Entries<ISoftDeletable>())
        {
            if (entry.State != EntityState.Deleted)
            {
                continue;
            }

            // Through the entry, so the save writes it even when EF does not look for changes again.
            entry.State = EntityState.Modified;
            entry.Property(nameof(ISoftDeletable.IsDeleted)).CurrentValue = true;
            entry.Property(nameof(ISoftDeletable.DeletedAtUtc)).CurrentValue = time.GetUtcNow().UtcDateTime;
        }

        return base.SavingChangesAsync(eventData, result, ct);
    }
}
