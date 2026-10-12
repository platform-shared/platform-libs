using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Platform.Shared.Kernel;

namespace Platform.Shared.Infrastructure.Persistence;

/// <summary>
/// Automatically sets audit fields (CreatedAtUtc, CreatedBy, UpdatedAtUtc, UpdatedBy)
/// on entities implementing IAuditable during SaveChanges.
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
                    entry.Entity.CreatedAtUtc = now;
                    entry.Entity.CreatedBy = userId;
                    entry.Entity.UpdatedAtUtc = now;
                    entry.Entity.UpdatedBy = userId;
                    break;
                case EntityState.Modified:
                    entry.Entity.UpdatedAtUtc = now;
                    entry.Entity.UpdatedBy = userId;
                    break;
            }
        }

        return base.SavingChangesAsync(eventData, result, ct);
    }
}
