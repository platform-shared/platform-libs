using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Platform.Shared.Infrastructure.Behaviors;

/// <summary>
/// A command as one unit of work, so a handler never saves: one database transaction around it — a store that saves by
/// itself inside it (ASP.NET Identity's <c>UserManager</c>) commits with the rest or not at all — and one
/// <c>SaveChangesAsync</c> at its end, in which the platform's interceptors stamp the audit fields and write the outbox
/// and the state history. Inside a transaction already open (a consumer's, in the transactional outbox) the command
/// joins it, and its owner commits. An aggregate that raised a domain event is saved though no field of it changed: the
/// event reaches the outbox only through the save. Commands only.
/// </summary>
public sealed class SaveChangesBehavior<TRequest, TResponse>(
    DbContext dbContext,
    ILogger<SaveChangesBehavior<TRequest, TResponse>> logger)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : ICommand<TResponse>
{
    /// <inheritdoc/>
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

internal static partial class PersistenceLog
{
    [LoggerMessage(Level = LogLevel.Debug, Message = "Persisted {ChangedEntries} change(s) for {RequestName}")]
    public static partial void Persisted(ILogger logger, int changedEntries, string requestName);
}
