using System.Diagnostics;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Platform.Shared.Kernel.Domain;
using Platform.Shared.Kernel.Primitives;

namespace Platform.Shared.Infrastructure.Persistence;

/// <summary>
/// Extracts domain events from aggregate roots, maps them to integration events via
/// <see cref="IDomainEventMapper"/>, fills the mandatory envelope, and publishes them
/// through MassTransit <see cref="IPublishEndpoint"/>.
/// Because the MassTransit EF Bus Outbox is configured (<c>UseBusOutbox</c>), these
/// <c>Publish</c> calls write into the OutboxMessage table within the same transaction
/// instead of going directly to RabbitMQ. The background <c>BusOutboxDeliveryService</c>
/// delivers them after commit.
/// <see cref="IPublishEndpoint"/> is resolved lazily (not in the constructor) to avoid a
/// circular dependency: the Bus Outbox's scoped publish endpoint depends on the DbContext,
/// which in turn is configured with this interceptor.
/// </summary>
public sealed class DomainEventDispatcherInterceptor : SaveChangesInterceptor
{
    private readonly IServiceProvider _serviceProvider;
    private readonly IDomainEventMapper _mapper;

    public DomainEventDispatcherInterceptor(IServiceProvider serviceProvider, IDomainEventMapper mapper)
    {
        _serviceProvider = serviceProvider;
        _mapper = mapper;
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

        Console.WriteLine($"[DomainEventDispatcher] SavingChanges: {aggregates.Count} aggregate(s) with events");

        if (aggregates.Count == 0)
        {
            return intResult;
        }

        var publishEndpoint = _serviceProvider.GetRequiredService<IPublishEndpoint>();

        foreach (var entry in aggregates)
        {
            var aggregateId = entry.Entity.Id;
            var events = entry.Entity.DomainEvents.ToList();
            entry.Entity.ClearDomainEvents();

            foreach (var domainEvent in events)
            {
                var integrationEvent = _mapper.Map(domainEvent);
                if (integrationEvent is null)
                {
                    continue;
                }

                integrationEvent = integrationEvent with
                {
                    EventId = GuidV7.NewGuid(),
                    OccurredAtUtc = DateTime.UtcNow,
                    TraceId = Activity.Current?.TraceId.ToString() ?? string.Empty,
                    CorrelationId = aggregateId
                };

                // Publish by runtime type so consumers subscribe to the concrete
                // event (e.g. InviteAcceptedEvent), not the IntegrationEvent base.
                await publishEndpoint.Publish(integrationEvent, integrationEvent.GetType(), ct);
            }
        }

        return intResult;
    }
}