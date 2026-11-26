using System.Collections.Concurrent;
using FluentAssertions;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NUnit.Framework;
using Platform.Shared.Infrastructure;
using Platform.Shared.Infrastructure.Persistence;
using Platform.Shared.Kernel.Abstractions;
using Platform.Shared.Kernel.Primitives;
using Platform.Shared.Messaging;
using Platform.Shared.Testing;

namespace Platform.Shared.IntegrationTests;

/// <summary>
/// Proves what a consumer that changes data may publish, on a real PostgreSQL and a real RabbitMQ, wired the
/// way a service is (<c>AddPlatformDbContext</c> + <c>AddPlatformMassTransit</c>): the events its aggregates
/// raise leave only when its change commits — a failed commit publishes nothing — and a redelivered message
/// is consumed once.
/// </summary>
[TestFixture]
public sealed class ConsumerOutboxTests
{
    // How long a stray event would take to arrive if it were going to; the broker round trip is milliseconds.
    private static readonly TimeSpan StrayEventWindow = TimeSpan.FromSeconds(2);

    private readonly FinishedDeliveries _deliveries = new();
    private IHost _host = null!;

    [OneTimeSetUp]
    public async Task OneTimeSetUp()
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Messaging:Retry:Intervals:0"] = "00:00:00.050",
            ["ConnectionStrings:Default"] = IntegrationTestFixture.ConnectionString
        });

        // The failed commits here are provoked (a duplicate key), so the bus's and EF Core's error logs are noise.
        builder.Logging.AddPlatformTestLogging("MassTransit", "Microsoft.EntityFrameworkCore");
        builder.Services.AddPlatformInfrastructure();
        builder.Services.AddScoped<IDomainEventMapper, TestDomainEventMapper>();
        builder.Services.AddScoped<ICurrentUserProvider>(_ => new StubCurrentUser(null));
        builder.Configuration["RabbitMQ:Host"] = IntegrationTestFixture.RabbitMqConnectionString;
        builder.Services.AddPlatformMassTransit<TestDbContext>(builder.Configuration, bus =>
        {
            bus.AddConsumer<CreateThingConsumer>();
            bus.AddConsumer<ThingHappenedListener>();
            bus.AddConsumer<CreateThingFaultRecorder>();
        });
        builder.Services.AddReceiveObserver(_ => _deliveries);
        builder.Services.AddPlatformDbContext<TestDbContext>(builder.Configuration);
        builder.Services.Configure<MassTransitHostOptions>(o => o.WaitUntilStarted = true);

        _host = builder.Build();
        await _host.StartAsync();
    }

    [OneTimeTearDown]
    public async Task OneTimeTearDown()
    {
        if (_host is not null)
        {
            await _host.StopAsync();
            _host.Dispose();
        }
    }

    private IBus Bus => _host.Services.GetRequiredService<IBus>();

    [Test]
    public async Task CommittedChange_ShouldPublishItsEvent()
    {
        TestLog.Arrange("a fresh thing id");
        var id = GuidV7.NewGuid();

        TestLog.Act("a consumer stores a thing that raises ThingHappened");
        await Bus.Publish(new CreateThing(id));

        TestLog.Assert("the thing is stored and ThingHappened reaches the broker once");
        (await Eventually.TrueAsync(() => ThingHappenedListener.Received.ContainsKey(id))).Should().BeTrue();
        ThingHappenedListener.Received[id].Should().Be(1);
        await using var ctx = TestDb.Create(IntegrationTestFixture.ConnectionString);
        (await ctx.EventfulAggregates.AnyAsync(a => a.Id == id)).Should().BeTrue();
    }

    [Test]
    public async Task FailedCommit_ShouldPublishNoEvent()
    {
        TestLog.Arrange("a thing already stored under the id the message will use");
        var id = GuidV7.NewGuid();
        await using (var ctx = TestDb.Create(IntegrationTestFixture.ConnectionString))
        {
            ctx.Add(EventfulAggregate.CreateSilent(id, "existing"));
            await ctx.SaveChangesAsync();
        }

        TestLog.Act("a consumer stores a thing with that id: it raises ThingHappened, then the insert fails");
        await Bus.Publish(new CreateThing(id));

        TestLog.Assert("the consumer faults, and no ThingHappened ever reaches the broker");
        (await Eventually.TrueAsync(() => CreateThingFaultRecorder.Faulted.ContainsKey(id))).Should().BeTrue();
        (await Eventually.TrueAsync(() => ThingHappenedListener.Received.ContainsKey(id), StrayEventWindow))
            .Should().BeFalse("an event must never announce a change that was not committed");
    }

    [Test]
    public async Task RedeliveredMessage_ShouldBeConsumedOnce()
    {
        TestLog.Arrange("one message id");
        var id = GuidV7.NewGuid();
        var messageId = NewId.NextGuid();

        TestLog.Act("deliver the same message twice (as the broker does after a lost acknowledgement)");
        await Bus.Publish(new CreateThing(id), context => context.MessageId = messageId);
        await Bus.Publish(new CreateThing(id), context => context.MessageId = messageId);

        TestLog.Assert("once both deliveries are done, the consumer has run once — so ThingHappened is published once");
        (await Eventually.TrueAsync(() => _deliveries.Done(messageId) == 2)).Should().BeTrue();
        CreateThingConsumer.Runs[id].Should().Be(1, "the second delivery is recognised by its message id");
        (await Eventually.TrueAsync(() => ThingHappenedListener.Received.ContainsKey(id))).Should().BeTrue();
        ThingHappenedListener.Received[id].Should().Be(1);
    }
}

public sealed record CreateThing(Guid Id);

/// <summary>Stores a thing whose aggregate raises ThingHappened — the shape of a service consumer that changes data.</summary>
internal sealed class CreateThingConsumer(TestDbContext db) : IConsumer<CreateThing>
{
    public static readonly ConcurrentDictionary<Guid, int> Runs = new();

    public async Task Consume(ConsumeContext<CreateThing> context)
    {
        Runs.AddOrUpdate(context.Message.Id, 1, (_, count) => count + 1);
        db.Add(EventfulAggregate.CreateAndRaise(context.Message.Id, "created"));
        await db.SaveChangesAsync(context.CancellationToken);
    }
}

internal sealed class ThingHappenedListener : IConsumer<ThingHappenedIntegrationEvent>
{
    public static readonly ConcurrentDictionary<Guid, int> Received = new();

    public Task Consume(ConsumeContext<ThingHappenedIntegrationEvent> context)
    {
        Received.AddOrUpdate(context.Message.ThingId, 1, (_, count) => count + 1);
        return Task.CompletedTask;
    }
}

internal sealed class CreateThingFaultRecorder : IConsumer<Fault<CreateThing>>
{
    public static readonly ConcurrentDictionary<Guid, bool> Faulted = new();

    public Task Consume(ConsumeContext<Fault<CreateThing>> context)
    {
        Faulted[context.Message.Message.Id] = true;
        return Task.CompletedTask;
    }
}
