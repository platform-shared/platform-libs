using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Platform.Shared.Infrastructure.Behaviors;

/// <summary>
/// Persistence pipeline behavior: calls SaveChangesAsync exactly once after a successful
/// command handler execution. Guarantees that all SaveChangesInterceptors (Audit, Outbox,
/// StateHistory, SoftDelete) fire inside this single call — audit stamps, outbox messages
/// and state-history rows are committed atomically with the business change.
/// Queries must not be wrapped by this behavior (register it for commands only, or use
/// the marker convention: queries live in the Queries namespace and bypass persistence).
/// </summary>
public sealed class SaveChangesBehavior<TRequest, TResponse>(
    IServiceProvider serviceProvider,
    ILogger<SaveChangesBehavior<TRequest, TResponse>> logger)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
{
    public async Task<TResponse> Handle(
        TRequest request,
        RequestHandlerDelegate<TResponse> next,
        CancellationToken ct)
    {
        var response = await next();

        // Resolve DbContext lazily: only command handlers run in a scope with a DbContext.
        var dbContext = serviceProvider.GetService<DbContext>();
        if (dbContext is null)
        {
            return response;
        }

        var changed = dbContext.ChangeTracker.Entries()
            .Count(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted);

        if (changed == 0)
        {
            return response;
        }

        await dbContext.SaveChangesAsync(ct);

        logger.LogDebug(
            "Persisted {ChangedEntries} change(s) for {RequestName}",
            changed,
            typeof(TRequest).Name);

        return response;
    }
}
