using Platform.Shared.Contracts;

namespace Platform.Shared.Infrastructure.Persistence;

/// <summary>
/// A service's map from its domain events to the integration events it publishes, registered after
/// <c>AddPlatformInfrastructure</c>. The platform fills each event's envelope at the save; a mapper sets only its
/// payload.
/// </summary>
public interface IDomainEventMapper
{
    /// <summary>The integration event of <paramref name="domainEvent"/>, its envelope left empty; null when it has none.</summary>
    IntegrationEvent? Map(IDomainEvent domainEvent);
}

/// <summary>The mapper of a service that publishes nothing: <c>AddPlatformInfrastructure</c> registers it.</summary>
public sealed class NullDomainEventMapper : IDomainEventMapper
{
    /// <inheritdoc/>
    public IntegrationEvent? Map(IDomainEvent domainEvent) => null;
}
