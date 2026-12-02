using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Platform.Shared.Infrastructure.Persistence;

/// <summary>
/// Turns the removal of an <see cref="ISoftDeletable"/> entity into a change at the save: its row stays, marked deleted at
/// the registered clock's time.
/// </summary>
public sealed class SoftDeleteInterceptor(TimeProvider time) : SaveChangesInterceptor
{
    /// <inheritdoc/>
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
