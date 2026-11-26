using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Platform.Shared.Kernel.Abstractions;
using Platform.Shared.Kernel.Domain;

namespace Platform.Shared.Infrastructure.Behaviors;

/// <summary>
/// Persistence pipeline behavior: runs a command as one unit of work and calls SaveChangesAsync exactly once at
/// its end. Guarantees that all SaveChangesInterceptors (Audit, Outbox, StateHistory, SoftDelete) fire inside
/// that call — audit stamps, outbox messages and state-history rows are committed atomically with the business
/// change.
/// <list type="bullet">
/// <item>The command runs in one database transaction: a store that saves on its own inside a handler (ASP.NET
/// Identity's <c>UserManager</c>) commits together with the rest, or not at all if the command throws. When a
/// transaction is already open (a consumer runs inside the transactional outbox), the command joins it and the
/// owner of that transaction commits.</item>
/// <item>An aggregate that raised a domain event counts as a change even if none of its fields changed: the event
/// reaches the outbox only through SaveChangesAsync.</item>
/// </list>
/// Constrained to <see cref="ICommand{TResponse}"/> so queries never trigger persistence.
/// </summary>
public sealed class SaveChangesBehavior<TRequest, TResponse>(
    DbContext dbContext,
    ILogger<SaveChangesBehavior<TRequest, TResponse>> logger)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : ICommand<TResponse>
{
    public async Task<TResponse> Handle(
        TRequest request,
        RequestHandlerDelegate<TResponse> next,
        CancellationToken ct)
    {
        if (dbContext.Database.CurrentTransaction is not null)
        {
            var joined = await next();
            await SaveAsync(ct);
            return joined;
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(ct);
        var response = await next();
        await SaveAsync(ct);
        await transaction.CommitAsync(ct);
        return response;
    }

    /// <summary>
    /// Looks for the command's changes once, then saves with EF's own detection off: every read of the change tracker
    /// below — here and in each interceptor — and the save itself would otherwise compare every tracked entity with its
    /// snapshot again (seven times a command). What an interceptor changes during the save it sets through the
    /// entity's entry, which EF sees without looking.
    /// </summary>
    private async Task SaveAsync(CancellationToken ct)
    {
        var tracker = dbContext.ChangeTracker;
        tracker.DetectChanges();
        var detecting = tracker.AutoDetectChangesEnabled;
        tracker.AutoDetectChangesEnabled = false;
        try
        {
            var changed = tracker.Entries()
                .Count(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted);
            var raisedEvents = tracker.Entries<AggregateRoot<Guid>>()
                .Any(e => e.Entity.DomainEvents.Count > 0);

            if (changed == 0 && !raisedEvents)
            {
                return;
            }

            await dbContext.SaveChangesAsync(ct);

            PersistenceLog.Persisted(logger, changed, typeof(TRequest).Name);
        }
        finally
        {
            tracker.AutoDetectChangesEnabled = detecting;
        }
    }
}

/// <summary>The line <see cref="SaveChangesBehavior{TRequest,TResponse}"/> writes.</summary>
internal static partial class PersistenceLog
{
    [LoggerMessage(Level = LogLevel.Debug, Message = "Persisted {ChangedEntries} change(s) for {RequestName}")]
    public static partial void Persisted(ILogger logger, int changedEntries, string requestName);
}
