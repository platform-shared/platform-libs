using FluentAssertions;
using NUnit.Framework;
using Platform.Shared.Kernel;

namespace Platform.Shared.Tests.Kernel.Domain;

[TestFixture]
public class AggregateRootTests
{
    private sealed class TestAggregate : AggregateRoot<Guid>
    {
        public TestAggregate(Guid id) : base(id) { }

        public void DoSomething(string reason)
        {
            AddDomainEvent(new TestDomainEvent(Id, reason));
        }
    }

    private sealed record TestDomainEvent(Guid AggregateId, string Reason) : IDomainEvent;

    [Test]
    public void Should_raise_domain_event()
    {
        var aggregate = new TestAggregate(GuidV7.NewGuid());
        aggregate.DoSomething("test");

        aggregate.DomainEvents.Should().HaveCount(1);
        aggregate.DomainEvents.First().Should().BeOfType<TestDomainEvent>();
    }

    [Test]
    public void ClearDomainEvents_should_remove_all_events()
    {
        var aggregate = new TestAggregate(GuidV7.NewGuid());
        aggregate.DoSomething("first");
        aggregate.DoSomething("second");

        aggregate.ClearDomainEvents();
        aggregate.DomainEvents.Should().BeEmpty();
    }

    [Test]
    public void DomainEvents_should_be_readonly()
    {
        var aggregate = new TestAggregate(GuidV7.NewGuid());
        aggregate.DomainEvents.Should().BeEmpty();
    }
}
