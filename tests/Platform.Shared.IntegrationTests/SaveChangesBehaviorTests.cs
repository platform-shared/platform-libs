using FluentAssertions;
using MassTransit;
using MassTransit.Testing;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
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
            await using (var ctx = TestDb.Create(Conn, new DomainEventDispatcherInterceptor(provider, new TestDomainEventMapper())))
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
