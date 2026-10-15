using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Platform.Shared.Kernel.Abstractions;

namespace Platform.Shared.Infrastructure.Behaviors;

/// <summary>
/// Persistence pipeline behavior: calls SaveChangesAsync exactly once after a successful
/// command handler execution. Guarantees that all SaveChangesInterceptors (Audit, Outbox,
/// StateHistory, SoftDelete) fire inside this single call — audit stamps, outbox messages
/// and state-history rows are committed atomically with the business change.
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
        var response = await next();

        var changed = dbContext.ChangeTracker.Entries()
            .Count(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted);

        Console.WriteLine($"[SaveChangesBehavior] {typeof(TRequest).Name}: {changed} changed entries");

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
