using System.Diagnostics;
using MassTransit;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace Platform.Shared.Infrastructure.Persistence;

/// <summary>
/// Takes the domain events the saved aggregates raised, maps each through the service's <see cref="IDomainEventMapper"/>,
/// fills the envelope of each integration event and publishes it — into the outbox, in the save's transaction (the bus
/// outbox), from which the bus delivers it after the commit. The publish endpoint is resolved at the save, not in the
/// constructor: the outbox's endpoint depends on the context this interceptor is part of.
/// </summary>
public sealed class DomainEventDispatcherInterceptor(
    IServiceProvider serviceProvider, IDomainEventMapper mapper, TimeProvider time) : SaveChangesInterceptor
{
    /// <inheritdoc/>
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

        if (aggregates.Count == 0)
        {
            return intResult;
        }

        var publishEndpoint = serviceProvider.GetRequiredService<IPublishEndpoint>();

        foreach (var entry in aggregates)
        {
            var aggregateId = entry.Entity.Id;
            var events = entry.Entity.DomainEvents.ToList();
            entry.Entity.ClearDomainEvents();

            foreach (var domainEvent in events)
            {
                var integrationEvent = mapper.Map(domainEvent);
                if (integrationEvent is null)
                {
                    continue;
                }

                integrationEvent = integrationEvent with
                {
                    EventId = GuidV7.NewGuid(),
                    OccurredAtUtc = time.GetUtcNow().UtcDateTime,
                    TraceId = Activity.Current?.TraceId.ToString() ?? string.Empty,
                    CorrelationId = aggregateId
                };

                // Publish by runtime type so consumers subscribe to the concrete
                // integration event, not the IntegrationEvent base.
                await publishEndpoint.Publish(integrationEvent, integrationEvent.GetType(), ct);
            }
        }

        return intResult;
    }
}
