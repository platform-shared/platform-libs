using FluentAssertions;
using MassTransit;
using MassTransit.Testing;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Platform.Shared.Infrastructure.Persistence;

namespace Platform.Shared.IntegrationTests;

/// <summary>
/// Verifies <see cref="DomainEventDispatcherInterceptor"/> extracts domain events from an
/// aggregate on SaveChanges, maps them via <see cref="IDomainEventMapper"/>, fills the
/// envelope (EventId + CorrelationId) and publishes them. Uses the in-memory MassTransit
/// test harness (no RabbitMQ); the full Outbox→broker chain is covered by the messaging tests on a real broker.
/// </summary>
[TestFixture]
public sealed class DomainEventDispatcherInterceptorTests
{
    private static string Conn => IntegrationTestFixture.ConnectionString;

    [Test]
    public async Task Publishes_MappedEvent_WithEnvelope_AndClearsDomainEvents()
    {
        await using var provider = new ServiceCollection()
            .AddMassTransitTestHarness()
            .BuildServiceProvider();

        var harness = provider.GetRequiredService<ITestHarness>();
        await harness.Start();
        try
        {
            var interceptor = new DomainEventDispatcherInterceptor(provider, new TestDomainEventMapper());
            var aggregate = EventfulAggregate.CreateAndRaise("x");

            await using (var ctx = TestDb.Create(Conn, interceptor))
            {
                ctx.Add(aggregate);
                await ctx.SaveChangesAsync();
            }

            (await harness.Published.Any<ThingHappenedIntegrationEvent>())
                .Should().BeTrue("the interceptor should publish the mapped integration event");

            var published = harness.Published.Select<ThingHappenedIntegrationEvent>().First().Context.Message;
            published.ThingId.Should().Be(aggregate.Id);
            published.CorrelationId.Should().Be(aggregate.Id, "the envelope correlation id is the aggregate id");
            published.EventId.Should().NotBe(Guid.Empty, "the interceptor fills the envelope");

            aggregate.DomainEvents.Should().BeEmpty("domain events are cleared after dispatch");
        }
        finally
        {
            await harness.Stop();
        }
    }

    [Test]
    public async Task NoDomainEvents_PublishesNothing()
    {
        await using var provider = new ServiceCollection()
            .AddMassTransitTestHarness()
            .BuildServiceProvider();

        var harness = provider.GetRequiredService<ITestHarness>();
        await harness.Start();
        try
        {
            var interceptor = new DomainEventDispatcherInterceptor(provider, new TestDomainEventMapper());

            await using (var ctx = TestDb.Create(Conn, interceptor))
            {
                ctx.Add(EventfulAggregate.CreateSilent("x"));
                await ctx.SaveChangesAsync();
            }

            (await harness.Published.Any<ThingHappenedIntegrationEvent>())
                .Should().BeFalse("an aggregate with no domain events publishes nothing");
        }
        finally
        {
            await harness.Stop();
        }
    }
}
