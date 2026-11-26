using FluentAssertions;
using MassTransit;
using MassTransit.Testing;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using Platform.Shared.Infrastructure.Behaviors;
using Platform.Shared.Infrastructure.Persistence;
using Platform.Shared.Kernel.Abstractions;
using Platform.Shared.Testing;

namespace Platform.Shared.IntegrationTests;

/// <summary>
/// <see cref="SaveChangesBehavior{TRequest,TResponse}"/> against a real PostgreSQL database: a command is one
/// transaction — what its handler saved on its own is rolled back when the command fails, and an outer
/// transaction is joined, its owner commits — and an event raised without a state change still reaches the bus.
/// </summary>
[TestFixture]
public sealed class SaveChangesBehaviorTests
{
    private static string Conn => IntegrationTestFixture.ConnectionString;

    [Test]
    public async Task ACommandThatFails_ShouldLeaveNothing_NotEvenWhatItsHandlerSavedItself()
    {
        var id = Guid.CreateVersion7();

        TestLog.Act("a command whose handler saves on its own, then fails");
        await using (var ctx = TestDb.Create(Conn))
        {
            var run = () => RunAsync(ctx, async () =>
            {
                ctx.Add(new NonStatefulThing(id, "saved by the handler itself"));
                await ctx.SaveChangesAsync();
                throw new InvalidOperationException("the command fails after its own save");
            });
            await run.Should().ThrowAsync<InvalidOperationException>();
        }

        TestLog.Assert("the handler's own save is rolled back with the command");
        (await ExistsAsync(id)).Should().BeFalse();
    }

    [Test]
    public async Task ACommandThatSucceeds_ShouldCommitItsHandlersOwnSave_AndTheFinalOne()
    {
        var savedByHandler = Guid.CreateVersion7();
        var savedAtTheEnd = Guid.CreateVersion7();

        await using (var ctx = TestDb.Create(Conn))
        {
            await RunAsync(ctx, async () =>
            {
                ctx.Add(new NonStatefulThing(savedByHandler, "saved by the handler itself"));
                await ctx.SaveChangesAsync();
                ctx.Add(new NonStatefulThing(savedAtTheEnd, "saved by the behavior"));
            });
        }

        (await ExistsAsync(savedByHandler)).Should().BeTrue();
        (await ExistsAsync(savedAtTheEnd)).Should().BeTrue();
    }

    [Test]
    public async Task InsideAnOuterTransaction_ShouldJoinIt_AndLeaveTheCommitToItsOwner()
    {
        var id = Guid.CreateVersion7();

        TestLog.Act("a command inside a transaction someone else opened (a consumer's outbox), which then rolls back");
        await using (var ctx = TestDb.Create(Conn))
        {
            await using var outer = await ctx.Database.BeginTransactionAsync();
            await RunAsync(ctx, () =>
            {
                ctx.Add(new NonStatefulThing(id, "saved inside the outer transaction"));
                return Task.CompletedTask;
            });
            await outer.RollbackAsync();
        }

        TestLog.Assert("the command did not commit on its own");
        (await ExistsAsync(id)).Should().BeFalse();
    }

    [Test]
    public async Task AnEventRaisedWithoutAStateChange_ShouldStillReachTheBus()
    {
        await using var provider = new ServiceCollection()
            .AddLogging(logging => logging.AddPlatformTestLogging())
            .AddMassTransitTestHarness()
            .BuildServiceProvider();
        var harness = provider.GetRequiredService<ITestHarness>();
        await harness.Start();
        try
        {
            TestLog.Arrange("a saved aggregate");
            var aggregate = EventfulAggregate.CreateSilent("quiet");
            await using (var ctx = TestDb.Create(Conn))
            {
                ctx.Add(aggregate);
                await ctx.SaveChangesAsync();
            }

            TestLog.Act("a command that only raises an event on it — no field changes");
            await using (var ctx = TestDb.Create(Conn, new DomainEventDispatcherInterceptor(provider, new TestDomainEventMapper(), TimeProvider.System)))
            {
                var loaded = await ctx.EventfulAggregates.SingleAsync(a => a.Id == aggregate.Id);
                await RunAsync(ctx, () =>
                {
                    loaded.Raise();
                    return Task.CompletedTask;
                });
            }

            TestLog.Assert("the event was published");
            (await harness.Published.Any<ThingHappenedIntegrationEvent>(m => m.Context.Message.ThingId == aggregate.Id))
                .Should().BeTrue();
        }
        finally
        {
            await harness.Stop();
        }
    }

    [Test]
    public async Task ACommand_ShouldLookForItsChangesOnce_ThroughEveryPlatformInterceptor()
    {
        await using var provider = new ServiceCollection()
            .AddLogging(logging => logging.AddPlatformTestLogging())
            .AddMassTransitTestHarness()
            .BuildServiceProvider();
        var harness = provider.GetRequiredService<ITestHarness>();
        await harness.Start();
        try
        {
            TestLog.Arrange("a saved auditable entity and aggregate; a context with every platform interceptor, counting EF's change detection");
            var thing = new AuditableThing(Guid.CreateVersion7(), "before");
            var aggregate = EventfulAggregate.CreateSilent("before");
            await using (var ctx = TestDb.Create(Conn))
            {
                ctx.AddRange(thing, aggregate);
                await ctx.SaveChangesAsync();
            }

            var detections = 0;
            var options = new DbContextOptionsBuilder<TestDbContext>()
                .UsePlatformNpgsql(Conn)
                .AddInterceptors(
                    new AuditableInterceptor(new StubCurrentUser("someone"), TimeProvider.System),
                    new SoftDeleteInterceptor(TimeProvider.System),
                    new StateHistoryInterceptor(new RecordingStateHistoryWriter()),
                    new DomainEventDispatcherInterceptor(provider, new TestDomainEventMapper(), TimeProvider.System))
                .LogTo(_ => detections++, [CoreEventId.DetectChangesStarting], LogLevel.Debug)
                .Options;
            await using var counted = new TestDbContext(options);
            var loadedThing = await counted.AuditableThings.SingleAsync(t => t.Id == thing.Id);
            var loadedAggregate = await counted.EventfulAggregates.SingleAsync(a => a.Id == aggregate.Id);
            detections = 0;

            TestLog.Act("a command that changes both and raises an event");
            await RunAsync(counted, () =>
            {
                loadedThing.Rename("after");
                loadedAggregate.Rename("after");
                loadedAggregate.Raise();
                return Task.CompletedTask;
            });

            TestLog.Assert("EF looked for the changes once, and they are saved");
            detections.Should().Be(1);
            await using var fresh = TestDb.Create(Conn);
            (await fresh.AuditableThings.SingleAsync(t => t.Id == thing.Id)).Name.Should().Be("after");
            (await fresh.EventfulAggregates.SingleAsync(a => a.Id == aggregate.Id)).Name.Should().Be("after");
        }
        finally
        {
            await harness.Stop();
        }
    }

    [Test]
    public async Task AChangeSavedByACommand_ShouldCarryItsAuditStamp()
    {
        TestLog.Arrange("an auditable entity saved by one user");
        var thing = new AuditableThing(Guid.CreateVersion7(), "before");
        await using (var ctx = TestDb.Create(Conn, new AuditableInterceptor(new StubCurrentUser("creator"), FixedTime.Morning)))
        {
            ctx.Add(thing);
            await ctx.SaveChangesAsync();
        }

        DateTime created;
        await using (var ctx = TestDb.Create(Conn))
        {
            created = (await ctx.AuditableThings.SingleAsync(t => t.Id == thing.Id)).UpdatedAtUtc;
        }

        TestLog.Act("another user renames it by a command");
        await using (var ctx = TestDb.Create(
            Conn, new AuditableInterceptor(new StubCurrentUser("editor"), new FixedTime(FixedTime.Morning.UtcNow.AddHours(1)))))
        {
            var loaded = await ctx.AuditableThings.SingleAsync(t => t.Id == thing.Id);
            await RunAsync(ctx, () =>
            {
                loaded.Rename("after");
                return Task.CompletedTask;
            });
        }

        TestLog.Assert("the stamp of the change is saved with it");
        await using var fresh = TestDb.Create(Conn);
        var saved = await fresh.AuditableThings.SingleAsync(t => t.Id == thing.Id);
        saved.UpdatedBy.Should().Be("editor");
        saved.UpdatedAtUtc.Should().BeAfter(created);
        saved.CreatedBy.Should().Be("creator");
    }

    [Test]
    public async Task ADeletionByACommand_ShouldKeepTheRow_MarkedDeleted()
    {
        var thing = new SoftDeletableThing(Guid.CreateVersion7(), "to delete");
        await using (var ctx = TestDb.Create(Conn))
        {
            ctx.Add(thing);
            await ctx.SaveChangesAsync();
        }

        await using (var ctx = TestDb.Create(Conn, new SoftDeleteInterceptor(TimeProvider.System)))
        {
            var loaded = await ctx.SoftDeletableThings.SingleAsync(t => t.Id == thing.Id);
            await RunAsync(ctx, () =>
            {
                ctx.Remove(loaded);
                return Task.CompletedTask;
            });
        }

        await using var fresh = TestDb.Create(Conn);
        var saved = await fresh.SoftDeletableThings.IgnoreQueryFilters().SingleAsync(t => t.Id == thing.Id);
        saved.IsDeleted.Should().BeTrue();
        saved.DeletedAtUtc.Should().NotBeNull();
    }

    private static Task<Unit> RunAsync(TestDbContext ctx, Func<Task> handler) =>
        new SaveChangesBehavior<TestCommand, Unit>(ctx, NullLogger<SaveChangesBehavior<TestCommand, Unit>>.Instance)
            .Handle(new TestCommand(), async () =>
            {
                await handler();
                return Unit.Value;
            }, CancellationToken.None);

    private static async Task<bool> ExistsAsync(Guid id)
    {
        await using var ctx = TestDb.Create(Conn);
        return await ctx.NonStatefulThings.AnyAsync(t => t.Id == id);
    }

    private sealed record TestCommand : ICommand<Unit>;
}
