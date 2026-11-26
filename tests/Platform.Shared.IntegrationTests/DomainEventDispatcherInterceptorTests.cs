using System.Diagnostics;
using FluentAssertions;
using MassTransit;
using MassTransit.Testing;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Platform.Shared.Infrastructure.Persistence;
using Platform.Shared.Testing;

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

    // The test harness logs every bus step at Debug unless the host's logging is configured.
    private static ServiceProvider HarnessProvider() => new ServiceCollection()
        .AddLogging(logging => logging.AddPlatformTestLogging())
        .AddMassTransitTestHarness()
        .BuildServiceProvider();

    [Test]
    public async Task Publishes_MappedEvent_WithEnvelope_AndClearsDomainEvents()
    {
        await using var provider = HarnessProvider();

        var harness = provider.GetRequiredService<ITestHarness>();
        await harness.Start();
        try
        {
            TestLog.Arrange("an aggregate that raised a domain event; a mapper to an integration event");
            var interceptor = new DomainEventDispatcherInterceptor(provider, new TestDomainEventMapper(), FixedTime.Morning);
            var aggregate = EventfulAggregate.CreateAndRaise("x");

            TestLog.Act("save it");
            await using (var ctx = TestDb.Create(Conn, interceptor))
            {
                ctx.Add(aggregate);
                await ctx.SaveChangesAsync();
            }

            TestLog.Assert("the mapped event is published with a filled envelope; the domain events are cleared");
            (await harness.Published.Any<ThingHappenedIntegrationEvent>())
                .Should().BeTrue("the interceptor should publish the mapped integration event");

            var published = harness.Published.Select<ThingHappenedIntegrationEvent>().First().Context.Message;
            published.ThingId.Should().Be(aggregate.Id);
            published.CorrelationId.Should().Be(aggregate.Id, "the envelope correlation id is the aggregate id");
            published.EventId.Should().NotBe(Guid.Empty, "the interceptor fills the envelope");
            published.OccurredAtUtc.Should().Be(FixedTime.Morning.UtcNow, "an event occurs at the clock's time");

            aggregate.DomainEvents.Should().BeEmpty("domain events are cleared after dispatch");
        }
        finally
        {
            await harness.Stop();
        }
    }

    [Test]
    public async Task Envelope_ShouldCarryTheTraceIdOfTheCurrentRequest()
    {
        await using var provider = HarnessProvider();

        var harness = provider.GetRequiredService<ITestHarness>();
        await harness.Start();
        try
        {
            TestLog.Arrange("the activity ASP.NET starts for a request (continuing the caller's traceparent)");
            using var request = new Activity("incoming-request").SetIdFormat(ActivityIdFormat.W3C).Start();
            var interceptor = new DomainEventDispatcherInterceptor(provider, new TestDomainEventMapper(), TimeProvider.System);

            TestLog.Act("save an aggregate that raised a domain event");
            await using (var ctx = TestDb.Create(Conn, interceptor))
            {
                ctx.Add(EventfulAggregate.CreateAndRaise("x"));
                await ctx.SaveChangesAsync();
            }

            TestLog.Assert("the published event's envelope carries the request's trace id");
            var published = harness.Published.Select<ThingHappenedIntegrationEvent>().First().Context.Message;
            published.TraceId.Should().Be(request.TraceId.ToString(),
                "the event carries the request's trace, so a consumer's work is found under the same id in Seq");
        }
        finally
        {
            await harness.Stop();
        }
    }

    [Test]
    public async Task NoDomainEvents_PublishesNothing()
    {
        await using var provider = HarnessProvider();

        var harness = provider.GetRequiredService<ITestHarness>();
        await harness.Start();
        try
        {
            var interceptor = new DomainEventDispatcherInterceptor(provider, new TestDomainEventMapper(), TimeProvider.System);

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
