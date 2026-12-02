namespace Platform.Shared.Kernel.Domain;

/// <summary>
/// The entity an aggregate is loaded, changed and saved through, and the one that raises its domain events: they leave
/// with its next save (<see cref="AddDomainEvent"/>). It is saved under optimistic concurrency — the platform's mapping
/// makes its row's version its concurrency token.
/// </summary>
public abstract class AggregateRoot<TId> : Entity<TId>
    where TId : notnull
{
    private readonly List<IDomainEvent> _domainEvents = [];

    /// <summary>An aggregate made by the domain, under the id it is given.</summary>
    protected AggregateRoot(TId id) : base(id) { }

    /// <summary>For EF Core alone, which sets the id when it materializes the aggregate.</summary>
    protected AggregateRoot() { }

    /// <summary>
    /// Domain events raised during the current operation. Cleared after dispatch.
    /// </summary>
    public IReadOnlyCollection<IDomainEvent> DomainEvents => _domainEvents.AsReadOnly();

    /// <summary>
    /// Records an event of a change this aggregate made: at its next save the platform maps it to an integration event
    /// (the service's <c>IDomainEventMapper</c>) and writes that to the outbox in the save's transaction, so it leaves
    /// only if the change commits.
    /// </summary>
    protected void AddDomainEvent(IDomainEvent domainEvent)
    {
        _domainEvents.Add(domainEvent);
    }

    /// <summary>Forgets the recorded events: the platform calls it once it has taken them at a save.</summary>
    public void ClearDomainEvents()
    {
        _domainEvents.Clear();
    }
}
