using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Platform.Shared.Kernel;

namespace Platform.Shared.Infrastructure.Persistence;

/// <summary>
/// Extracts domain events from aggregate roots and publishes them via MassTransit IPublishEndpoint.
/// Because MassTransit EF Outbox is configured, these Publish calls insert into the OutboxMessage table
/// within the same transaction — not directly to Kafka.
/// </summary>
public sealed class OutboxInterceptor : SaveChangesInterceptor
{
    private readonly IPublishEndpoint _publishEndpoint;

    public OutboxInterceptor(IPublishEndpoint publishEndpoint)
    {
        _publishEndpoint = publishEndpoint;
    }

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken ct = default)
    {
        var intResult = await base.SavingChangesAsync(eventData, result, ct);

        if (eventData.Context is null)
        {
            return intResult;
        }

        var aggregates = eventData.Context.ChangeTracker
            .Entries<AggregateRoot<Guid>>()
            .Where(e => e.Entity.DomainEvents.Count > 0)
            .ToList();

        foreach (var entry in aggregates)
        {
            var events = entry.Entity.DomainEvents.ToList();
            entry.Entity.ClearDomainEvents();

            foreach (var domainEvent in events)
            {
                // Publish via MassTransit — will be routed to Outbox table
                await _publishEndpoint.Publish(domainEvent, ct);
            }
        }

        return intResult;
    }
}
