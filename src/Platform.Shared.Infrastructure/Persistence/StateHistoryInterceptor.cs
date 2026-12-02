using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Platform.Shared.Infrastructure.Persistence;

/// <summary>
/// Hands every added or changed <see cref="IStatefulEntity"/> of a save to the service's <see cref="IStateHistoryWriter"/>,
/// which writes its transition to the service's own append-only journal table; with no writer registered, nothing is
/// written.
/// </summary>
public sealed class StateHistoryInterceptor : SaveChangesInterceptor
{
    private readonly IStateHistoryWriter? _writer;

    /// <summary>The interceptor of a service with a state journal, or — <paramref name="writer"/> null — of one without.</summary>
    public StateHistoryInterceptor(IStateHistoryWriter? writer = null)
    {
        _writer = writer;
    }

    /// <inheritdoc/>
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
/// A service's writer of its state journal: it turns a stateful entity's change into the journal row it adds, in the same
/// save. Registered by the service; the platform's interceptor calls it.
/// </summary>
public interface IStateHistoryWriter
{
    /// <summary>
    /// Called during a save for every added or modified stateful entity — a change of another property included: a writer
    /// that journals state changes alone compares the entry's original and current state.
    /// </summary>
    Task WriteTransitionAsync(DbContext context, Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry entry, CancellationToken ct);
}
