using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Platform.Shared.Infrastructure.Persistence;

/// <summary>
/// Stamps an <see cref="IAuditable"/> entity at each save: a new one's making and change, a changed one's change — the
/// time by the registered clock, the caller by <see cref="ICurrentUserProvider"/>. Each is set through the entity's
/// entry, so the save writes it even when EF does not look for changes again (a command's save looks once, before it).
/// </summary>
public sealed class AuditableInterceptor(ICurrentUserProvider currentUser, TimeProvider time) : SaveChangesInterceptor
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

        var now = time.GetUtcNow().UtcDateTime;
        var userId = currentUser.CurrentUserId;

        foreach (var entry in eventData.Context.ChangeTracker.Entries<IAuditable>())
        {
            switch (entry.State)
            {
                case EntityState.Added:
                    entry.Property(nameof(IAuditable.CreatedAtUtc)).CurrentValue = now;
                    entry.Property(nameof(IAuditable.CreatedBy)).CurrentValue = userId;
                    entry.Property(nameof(IAuditable.UpdatedAtUtc)).CurrentValue = now;
                    entry.Property(nameof(IAuditable.UpdatedBy)).CurrentValue = userId;
                    break;
                case EntityState.Modified:
                    entry.Property(nameof(IAuditable.UpdatedAtUtc)).CurrentValue = now;
                    entry.Property(nameof(IAuditable.UpdatedBy)).CurrentValue = userId;
                    break;
            }
        }

        return base.SavingChangesAsync(eventData, result, ct);
    }
}
