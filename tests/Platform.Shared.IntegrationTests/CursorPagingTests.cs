using System.Text.Json;
using FluentAssertions;
using FluentValidation;
using NUnit.Framework;
using Platform.Shared.Infrastructure.Persistence;
using Platform.Shared.Kernel.Paging;
using Platform.Shared.Testing;

namespace Platform.Shared.IntegrationTests;

/// <summary>
/// A feed read by keyset on a real PostgreSQL: every row once and in order while rows are added during the walk;
/// the first item's cursor reads what arrived later; a cursor whose key is not the field's type is a 400; and
/// every sort, in both directions and with a cursor, is served by its index.
/// </summary>
[TestFixture]
public sealed class CursorPagingTests
{
    private static readonly ListSpec<FeedItem> Feed =
        new ListSpec<FeedItem>(new ListSortSpec(["name"], "-id"), f => f.Id).SortBy("name", f => f.Name);

    [TestCase("-id")]
    [TestCase("id")]
    [TestCase("name")]
    [TestCase("-name")]
    public async Task Walk_ShouldReadEveryRowOnce_InOrder_WhileRowsAreAdded(string sort)
    {
        TestLog.Arrange("a feed of 23 rows");
        var group = Guid.CreateVersion7();
        var existing = await AddAsync(group, 23);
        var descending = sort.StartsWith('-');

        TestLog.Act($"walk it by {sort}, 5 per page, adding 2 rows after every page");
        var walked = await ListChecks.WalkAsync(
            cursor => ReadAsync(group, new CursorPageRequest(5, descending ? cursor : null, descending ? null : cursor, sort)),
            item => item.Id,
            betweenPages: () => AddAsync(group, 2));

        TestLog.Assert("every row that existed is read once, all in the sort's order");
        walked.Select(i => i.Id).Should().Contain(existing.Select(i => i.Id));
        var order = sort.TrimStart('-') == "name"
            ? walked.Select(i => (i.Name, i.Id)).ToList()
            : walked.Select(i => (string.Empty, i.Id)).ToList();
        var expected = descending ? order.OrderByDescending(x => x.Item1, StringComparer.Ordinal).ThenByDescending(x => x.Id)
            : order.OrderBy(x => x.Item1, StringComparer.Ordinal).ThenBy(x => x.Id);
        order.Should().Equal(expected);
    }

    [Test]
    public async Task FirstItemsCursor_ShouldReadWhatArrivedLater_InTheListOrder()
    {
        TestLog.Arrange("the latest page of a feed; then three rows arrive");
        // The rows that arrive are a millisecond later: ids made in one millisecond are in no order, so one of them could
        // otherwise sort before the cursor.
        var group = Guid.CreateVersion7();
        var now = DateTimeOffset.UtcNow;
        await AddAsync(group, 4, now);
        var latest = await ReadAsync(group, new CursorPageRequest(10));
        var arrived = await AddAsync(group, 3, now.AddMilliseconds(1));

        TestLog.Act("read after the first item's cursor");
        var newer = await ReadAsync(group, new CursorPageRequest(10, After: latest.PreviousCursor));

        TestLog.Assert("exactly the new rows, newest first, nothing more");
        // Ids made in the same millisecond are ordered by their random part, so the expected order is the ids' own.
        newer.Items.Select(i => i.Id).Should().Equal(arrived.Select(i => i.Id).OrderDescending());
        newer.HasMore.Should().BeFalse();
    }

    [Test]
    public async Task CursorWithAKeyOfAnotherType_ShouldBeRefusedUnderItsParameter()
    {
        var cursor = new PageCursor("name,id", [JsonSerializer.SerializeToElement(new { not = "a name" })], Guid.CreateVersion7());

        var read = () => ReadAsync(Guid.CreateVersion7(), new CursorPageRequest(5, After: cursor.Encode(), Sort: "name"));

        (await read.Should().ThrowAsync<ValidationException>()).Which.Errors.Should().ContainSingle()
            .Which.ErrorCode.Should().Be(ListErrorCodes.InvalidCursor);
    }

    [TestCase("-id")]
    [TestCase("id")]
    [TestCase("name")]
    [TestCase("-name")]
    public async Task EverySort_WithACursor_ShouldBeServedByAnIndex(string sort)
    {
        var group = Guid.CreateVersion7();
        var first = await ReadAsync(group, new CursorPageRequest(1, Sort: sort), seed: 3);
        await using var db = TestDb.Create(IntegrationTestFixture.ConnectionString);

        var query = db.FeedItems.Where(f => f.Group == group)
            .ToCursorQuery(Feed, new CursorPageRequest(1, Before: first.NextCursor, Sort: sort));

        await ListChecks.AssertIndexedAsync(db, query, "feed_items");
    }

    private static async Task<CursorPage<FeedItem>> ReadAsync(Guid group, CursorPageRequest request, int seed = 0)
    {
        if (seed > 0)
        {
            await AddAsync(group, seed);
        }

        await using var db = TestDb.Create(IntegrationTestFixture.ConnectionString);
        return await db.FeedItems.Where(f => f.Group == group).ToCursorPageAsync(Feed, request);
    }

    private static async Task<List<FeedItem>> AddAsync(Guid group, int count, DateTimeOffset? at = null)
    {
        var items = Enumerable.Range(0, count)
            .Select(_ => new FeedItem(
                at is { } time ? Guid.CreateVersion7(time) : Guid.CreateVersion7(), group, $"n-{Random.Shared.Next(1000):D4}"))
            .ToList();
        await using var db = TestDb.Create(IntegrationTestFixture.ConnectionString);
        db.FeedItems.AddRange(items);
        await db.SaveChangesAsync();
        return items;
    }
}
