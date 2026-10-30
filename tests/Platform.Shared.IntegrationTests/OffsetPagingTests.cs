using FluentAssertions;
using NUnit.Framework;
using Platform.Shared.Infrastructure.Persistence;
using Platform.Shared.Kernel.Paging;
using Platform.Shared.Testing;

namespace Platform.Shared.IntegrationTests;

/// <summary>
/// A registry read by offset on a real PostgreSQL: its pages, read one after another, hold every row once in the
/// order the request names — ties broken by the id, also when the id is named with its own direction — with the
/// total of the filtered rows; a page past the end is empty; and every order is served by an index.
/// </summary>
[TestFixture]
public sealed class OffsetPagingTests
{
    private static readonly ListSpec<FeedItem> Registry =
        new ListSpec<FeedItem>(new ListSortSpec(["name"], "-id"), f => f.Id).SortBy("name", f => f.Name);

    [TestCase("-id")]
    [TestCase("name")]
    [TestCase("-name")]
    [TestCase("name,-id")]
    public async Task Pages_ShouldHoldEveryRowOnce_InTheOrderNamed_WithTheTotal(string sort)
    {
        TestLog.Arrange("a registry of 23 rows, many sharing a name");
        var group = Guid.CreateVersion7();
        var rows = await AddAsync(group, 23);

        TestLog.Act($"read it by {sort}, 5 per page, page after page");
        var pages = new List<OffsetPage<FeedItem>>();
        for (var page = 1; page <= 5; page++)
        {
            pages.Add(await ReadAsync(group, new OffsetPageRequest(page, 5, sort)));
        }

        TestLog.Assert("the pages hold every row once, in the order named, and each knows the total");
        pages.Should().AllSatisfy(p => p.TotalItems.Should().Be(23));
        pages.Select(p => p.Items.Count).Should().Equal(5, 5, 5, 5, 3);
        pages.SelectMany(p => p.Items).Select(i => i.Id).Should().Equal(Ordered(rows, sort).Select(i => i.Id));
    }

    [Test]
    public async Task APagePastTheEnd_ShouldBeEmpty_WithTheTotal()
    {
        var group = Guid.CreateVersion7();
        await AddAsync(group, 3);

        var page = await ReadAsync(group, new OffsetPageRequest(2, 5));

        page.Items.Should().BeEmpty();
        page.TotalItems.Should().Be(3);
    }

    [TestCase("-id")]
    [TestCase("id")]
    [TestCase("name")]
    [TestCase("-name")]
    public async Task EveryOrder_ShouldBeServedByAnIndex(string sort)
    {
        var group = Guid.CreateVersion7();
        await AddAsync(group, 3);
        await using var db = TestDb.Create(IntegrationTestFixture.ConnectionString);

        var query = db.FeedItems.Where(f => f.Group == group).ToOffsetQuery(Registry, new OffsetPageRequest(2, 1, sort));

        await ListChecks.AssertIndexedAsync(db, query, "feed_items");
    }

    private static IEnumerable<FeedItem> Ordered(IEnumerable<FeedItem> rows, string sort) => sort switch
    {
        "-id" => rows.OrderByDescending(r => r.Id),
        "name" => rows.OrderBy(r => r.Name, StringComparer.Ordinal).ThenBy(r => r.Id),
        "-name" => rows.OrderByDescending(r => r.Name, StringComparer.Ordinal).ThenByDescending(r => r.Id),
        "name,-id" => rows.OrderBy(r => r.Name, StringComparer.Ordinal).ThenByDescending(r => r.Id),
        _ => throw new ArgumentOutOfRangeException(nameof(sort), sort, null)
    };

    private static async Task<OffsetPage<FeedItem>> ReadAsync(Guid group, OffsetPageRequest request)
    {
        await using var db = TestDb.Create(IntegrationTestFixture.ConnectionString);
        return await db.FeedItems.Where(f => f.Group == group).ToOffsetPageAsync(Registry, request);
    }

    private static async Task<List<FeedItem>> AddAsync(Guid group, int count)
    {
        // Four names for the whole registry, so most rows tie on the name and the id decides.
        var items = Enumerable.Range(0, count)
            .Select(i => new FeedItem(Guid.CreateVersion7(), group, $"n-{i % 4}"))
            .ToList();
        await using var db = TestDb.Create(IntegrationTestFixture.ConnectionString);
        db.FeedItems.AddRange(items);
        await db.SaveChangesAsync();
        return items;
    }
}
