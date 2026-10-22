using Platform.Shared.Contracts;
using Platform.Shared.Kernel.Domain;

namespace Platform.Shared.Infrastructure.Persistence;

/// <summary>
/// Maps a domain event to its integration event shape. Each service registers its
/// own implementation. The returned event carries only the business payload — the
/// envelope (EventId, OccurredAtUtc, TraceId, CorrelationId) is filled by the
/// <see cref="DomainEventDispatcherInterceptor"/>, never by the mapper.
/// Return <c>null</c> when a domain event has no integration counterpart.
/// </summary>
public interface IDomainEventMapper
{
    IntegrationEvent? Map(IDomainEvent domainEvent);
}

/// <summary>
/// No-op default mapper registered by <c>AddPlatformInfrastructure</c>. Services
/// that publish integration events override it with their own implementation.
/// </summary>
public sealed class NullDomainEventMapper : IDomainEventMapper
{
    public IntegrationEvent? Map(IDomainEvent domainEvent) => null;
}
