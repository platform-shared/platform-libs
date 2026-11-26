using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Platform.Shared.Contracts;
using Platform.Shared.Infrastructure.Persistence;
using Platform.Shared.Kernel.Abstractions;
using Platform.Shared.Kernel.Domain;
using Platform.Shared.Kernel.Primitives;

namespace Platform.Shared.IntegrationTests;

// Minimal throwaway entities + DbContext used only to exercise the platform interceptors
// against a real PostgreSQL database. They carry no business meaning.

internal sealed class AuditableThing : Entity<Guid>, IAuditable
{
    public string Name { get; private set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; }
    public string? CreatedBy { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    public string? UpdatedBy { get; set; }

    public AuditableThing(Guid id, string name) : base(id) => Name = name;
    private AuditableThing() { }

    public void Rename(string name) => Name = name;
}

internal sealed class SoftDeletableThing : Entity<Guid>, ISoftDeletable
{
    public string Name { get; private set; } = string.Empty;
    public bool IsDeleted { get; set; }
    public DateTime? DeletedAtUtc { get; set; }

    public SoftDeletableThing(Guid id, string name) : base(id) => Name = name;
    private SoftDeletableThing() { }
}

internal sealed class StatefulThing : Entity<Guid>, IStatefulEntity
{
    public string Name { get; private set; } = string.Empty;

    public StatefulThing(Guid id, string name) : base(id) => Name = name;
    private StatefulThing() { }
}

internal sealed class NonStatefulThing : Entity<Guid>
{
    public string Name { get; private set; } = string.Empty;

    public NonStatefulThing(Guid id, string name) : base(id) => Name = name;
    private NonStatefulThing() { }
}

internal sealed record ThingHappened(Guid ThingId) : IDomainEvent;

public sealed record ThingHappenedIntegrationEvent : IntegrationEvent
{
    public Guid ThingId { get; init; }
}

internal sealed class EventfulAggregate : AggregateRoot<Guid>
{
    public string Name { get; private set; } = string.Empty;

    private EventfulAggregate() { }
    private EventfulAggregate(Guid id, string name) : base(id) => Name = name;

    public static EventfulAggregate CreateAndRaise(string name) => CreateAndRaise(GuidV7.NewGuid(), name);

    public static EventfulAggregate CreateAndRaise(Guid id, string name)
    {
        var aggregate = new EventfulAggregate(id, name);
        aggregate.AddDomainEvent(new ThingHappened(aggregate.Id));
        return aggregate;
    }

    public static EventfulAggregate CreateSilent(string name) => CreateSilent(GuidV7.NewGuid(), name);

    public static EventfulAggregate CreateSilent(Guid id, string name) => new(id, name);

    /// <summary>Raises the event without changing any field.</summary>
    public void Raise() => AddDomainEvent(new ThingHappened(Id));

    public void Rename(string name) => Name = name;
}

/// <summary>A row of a feed: a group it belongs to (a conversation, say) and a name it can be sorted by.</summary>
internal sealed class FeedItem(Guid id, Guid group, string name)
{
    public Guid Id { get; private set; } = id;
    public Guid Group { get; private set; } = group;
    public string Name { get; private set; } = name;
}

/// <summary>Maps the test domain event to a test integration event; everything else → null.</summary>
internal sealed class TestDomainEventMapper : IDomainEventMapper
{
    public IntegrationEvent? Map(IDomainEvent domainEvent) =>
        domainEvent is ThingHappened t ? new ThingHappenedIntegrationEvent { ThingId = t.ThingId } : null;
}

internal sealed class StubCurrentUser(string? userId) : ICurrentUserProvider
{
    public string? CurrentUserId => userId;
}

/// <summary>A clock that always tells one time — whole seconds, so the database keeps it exactly.</summary>
internal sealed class FixedTime(DateTime utc) : TimeProvider
{
    public static readonly FixedTime Morning = new(new DateTime(2030, 1, 2, 9, 30, 0, DateTimeKind.Utc));

    public DateTime UtcNow => utc;

    public override DateTimeOffset GetUtcNow() => new(utc);
}

/// <summary>Records which stateful entities the StateHistoryInterceptor handed to the writer.</summary>
internal sealed class RecordingStateHistoryWriter : IStateHistoryWriter
{
    public List<Guid> Written { get; } = [];

    public Task WriteTransitionAsync(DbContext context, EntityEntry entry, CancellationToken ct)
    {
        Written.Add((Guid)entry.Property("Id").CurrentValue!);
        return Task.CompletedTask;
    }
}

internal sealed class TestDbContext(DbContextOptions<TestDbContext> options) : DbContext(options)
{
    public DbSet<AuditableThing> AuditableThings => Set<AuditableThing>();
    public DbSet<SoftDeletableThing> SoftDeletableThings => Set<SoftDeletableThing>();
    public DbSet<StatefulThing> StatefulThings => Set<StatefulThing>();
    public DbSet<NonStatefulThing> NonStatefulThings => Set<NonStatefulThing>();
    public DbSet<EventfulAggregate> EventfulAggregates => Set<EventfulAggregate>();
    public DbSet<FeedItem> FeedItems => Set<FeedItem>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        // A feed's indexes: one per sort, each led by the group the feed is read in and closed by the id.
        b.Entity<FeedItem>().HasIndex(f => new { f.Group, f.Id });
        b.Entity<FeedItem>().HasIndex(f => new { f.Group, f.Name, f.Id });
        b.Entity<AuditableThing>();
        b.Entity<SoftDeletableThing>().HasQueryFilter(e => !e.IsDeleted);
        b.Entity<StatefulThing>();
        b.Entity<NonStatefulThing>();
        b.Entity<EventfulAggregate>().Ignore(e => e.DomainEvents);

        // The MassTransit inbox/outbox tables, as every service DbContext has them.
        b.AddTransactionalOutboxEntities();
    }
}

internal static class TestDb
{
    public static TestDbContext Create(string connectionString, params IInterceptor[] interceptors)
    {
        // The platform database configuration, as AddPlatformDbContext applies it — the schema the tests create.
        var options = new DbContextOptionsBuilder<TestDbContext>()
            .UsePlatformNpgsql(connectionString)
            .AddInterceptors(interceptors)
            .Options;
        return new TestDbContext(options);
    }
}
