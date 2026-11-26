using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using NUnit.Framework;
using Platform.Shared.Infrastructure.Persistence;
using Platform.Shared.Testing;

namespace Platform.Shared.IntegrationTests;

/// <summary>
/// Verifies <see cref="SoftDeleteInterceptor"/> turns a delete into a soft delete
/// (row kept, IsDeleted/DeletedAtUtc set) and that the global query filter hides it.
/// </summary>
[TestFixture]
public sealed class SoftDeleteInterceptorTests
{
    private static string Conn => IntegrationTestFixture.ConnectionString;

    [Test]
    public async Task Remove_SoftDeletes_AndFiltersFromQueries()
    {
        TestLog.Arrange("a saved soft-deletable entity");
        var id = Guid.CreateVersion7();

        await using (var ctx = TestDb.Create(Conn, new SoftDeleteInterceptor(FixedTime.Morning)))
        {
            ctx.Add(new SoftDeletableThing(id, "x"));
            await ctx.SaveChangesAsync();
        }

        TestLog.Act("remove it in a fresh context");
        await using (var ctx = TestDb.Create(Conn, new SoftDeleteInterceptor(FixedTime.Morning)))
        {
            var entity = await ctx.SoftDeletableThings.SingleAsync(x => x.Id == id);
            ctx.Remove(entity);
            await ctx.SaveChangesAsync();
        }

        TestLog.Assert("queries no longer see it, but the row is kept and flagged");
        await using (var ctx = TestDb.Create(Conn))
        {
            (await ctx.SoftDeletableThings.AnyAsync(x => x.Id == id))
                .Should().BeFalse("the global query filter must hide soft-deleted rows");

            var raw = await ctx.SoftDeletableThings.IgnoreQueryFilters().SingleAsync(x => x.Id == id);
            raw.IsDeleted.Should().BeTrue("the row is kept, only flagged");
            raw.DeletedAtUtc.Should().Be(FixedTime.Morning.UtcNow, "the time of the deletion is the clock's");
        }
    }
}
