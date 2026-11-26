using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using NUnit.Framework;
using Platform.Shared.Infrastructure.Persistence;
using Platform.Shared.Kernel.Abstractions;
using Platform.Shared.Testing;

namespace Platform.Shared.IntegrationTests;

/// <summary>
/// What the platform maps on every DbContext by itself (<c>UsePlatformNpgsql</c>), so no entity's configuration repeats
/// it: an aggregate's optimistic concurrency on PostgreSQL's <c>xmin</c>, and the bound of an auditable entity's
/// "who" columns. The test model declares neither.
/// </summary>
[TestFixture]
public sealed class PlatformMappingTests
{
    private static string Conn => IntegrationTestFixture.ConnectionString;

    [Test]
    public async Task AnAggregate_ShouldCarryXmin_AsItsConcurrencyToken()
    {
        await using var ctx = TestDb.Create(Conn);

        var xmin = ctx.Model.FindEntityType(typeof(EventfulAggregate))!.FindProperty(PlatformMapping.ConcurrencyToken);

        xmin.Should().NotBeNull();
        xmin!.IsConcurrencyToken.Should().BeTrue();
        xmin.ValueGenerated.Should().Be(ValueGenerated.OnAddOrUpdate);
        xmin.ClrType.Should().Be<uint>();
        xmin.GetColumnName().Should().Be("xmin");
    }

    [Test]
    public async Task AnEntityThatIsNoAggregate_ShouldCarryNoConcurrencyToken()
    {
        await using var ctx = TestDb.Create(Conn);

        ctx.Model.FindEntityType(typeof(NonStatefulThing))!.FindProperty(PlatformMapping.ConcurrencyToken).Should().BeNull();
    }

    [TestCase(nameof(IAuditable.CreatedBy))]
    [TestCase(nameof(IAuditable.UpdatedBy))]
    public async Task AnAuditableEntity_ShouldBoundWhoChangedIt(string property)
    {
        await using var ctx = TestDb.Create(Conn);

        ctx.Model.FindEntityType(typeof(AuditableThing))!.FindProperty(property)!.GetMaxLength()
            .Should().Be(PlatformMapping.AuditActorMaxLength);
    }

    [Test]
    public async Task TwoChangesOfOneAggregate_ShouldLetTheFirstWin_AndRefuseTheSecond()
    {
        TestLog.Arrange("a saved aggregate, loaded by two contexts");
        var aggregate = EventfulAggregate.CreateSilent("first");
        await using (var ctx = TestDb.Create(Conn))
        {
            ctx.Add(aggregate);
            await ctx.SaveChangesAsync();
        }

        await using var first = TestDb.Create(Conn);
        await using var second = TestDb.Create(Conn);
        var mine = await first.EventfulAggregates.SingleAsync(a => a.Id == aggregate.Id);
        var theirs = await second.EventfulAggregates.SingleAsync(a => a.Id == aggregate.Id);

        TestLog.Act("both rename it; the first saves, then the second");
        mine.Rename("mine");
        await first.SaveChangesAsync();
        theirs.Rename("theirs");
        var save = async () => await second.SaveChangesAsync();

        TestLog.Assert("the second change is refused: the row moved on since it was read");
        await save.Should().ThrowAsync<DbUpdateConcurrencyException>();
    }
}
