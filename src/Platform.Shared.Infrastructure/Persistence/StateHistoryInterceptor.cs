using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Platform.Shared.Kernel;

namespace Platform.Shared.Infrastructure.Persistence;

/// <summary>
/// Writes state transitions to append-only journal tables for entities implementing IStatefulEntity.
/// The actual journal table mapping is defined per-service in its DbContext.
/// This interceptor provides the hook — services override what to do with changed stateful entities.
/// </summary>
public sealed class StateHistoryInterceptor : SaveChangesInterceptor
{
    private readonly IStateHistoryWriter? _writer;

    public StateHistoryInterceptor(IStateHistoryWriter? writer = null)
    {
        _writer = writer;
    }

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken ct = default)
    {
        var intResult = await base.SavingChangesAsync(eventData, result, ct);

        if (eventData.Context is null || _writer is null)
        {
            return intResult;
        }

        var statefulEntities = eventData.Context.ChangeTracker
            .Entries<IStatefulEntity>()
            .Where(e => e.State is EntityState.Added or EntityState.Modified)
            .ToList();

        foreach (var entry in statefulEntities)
        {
            await _writer.WriteTransitionAsync(eventData.Context, entry, ct);
        }

        return intResult;
    }
}

/// <summary>
/// Service-specific hook for writing state transitions to journal tables.
/// Each service implements this to map its IStatefulEntity types to concrete journal entities.
/// </summary>
public interface IStateHistoryWriter
{
    Task WriteTransitionAsync(DbContext context, Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry entry, CancellationToken ct);
}
