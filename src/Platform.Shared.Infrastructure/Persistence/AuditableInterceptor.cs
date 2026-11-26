using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Platform.Shared.Kernel;

namespace Platform.Shared.Infrastructure.Persistence;

/// <summary>
/// Automatically sets audit fields (CreatedAtUtc, CreatedBy, UpdatedAtUtc, UpdatedBy)
/// on entities implementing IAuditable during SaveChanges. Each is set through the entity's entry, so the save
/// writes it even when EF does not look for changes again (a command's save looks once, before it).
/// </summary>
public sealed class AuditableInterceptor : SaveChangesInterceptor
{
    private readonly ICurrentUserProvider _currentUser;

    public AuditableInterceptor(ICurrentUserProvider currentUser)
    {
        _currentUser = currentUser;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken ct = default)
    {
        if (eventData.Context is null)
        {
            return base.SavingChangesAsync(eventData, result, ct);
        }

        var now = DateTime.UtcNow;
        var userId = _currentUser.CurrentUserId;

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
