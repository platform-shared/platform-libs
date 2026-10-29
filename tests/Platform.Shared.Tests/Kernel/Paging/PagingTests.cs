using System.Text.Json;
using FluentAssertions;
using NUnit.Framework;
using Platform.Shared.Kernel.Paging;

namespace Platform.Shared.Tests.Kernel.Paging;

/// <summary>
/// The list order and the cursor: a sort is read only from the fields a resource declares and always ends with the
/// id; a cursor round-trips, and one that is malformed, tampered into nonsense or read under another order is
/// refused (never thrown).
/// </summary>
[TestFixture]
public class PagingTests
{
    private static readonly ListSortSpec Feed = new(["sentAt", "displayName"], "-id");
    private static readonly ListSortSpec Registry = new(["registeredAt", "displayName"], "-registeredAt", MaxFields: 2);

    [TestCase(null, "-id")]
    [TestCase("", "-id")]
    [TestCase("-sentAt", "-sentAt,-id")]
    [TestCase("displayName", "displayName,id")]
    [TestCase("displayName,-id", "displayName,-id")]
    public void Sort_ShouldReadDeclaredFields_AndEndWithTheId(string? text, string signature)
    {
        Feed.TryParse(text, out var sort).Should().BeTrue();

        sort!.Signature.Should().Be(signature);
    }

    [TestCase("password")]
    [TestCase("sentAt,displayName")]
    [TestCase("sentAt,sentAt")]
    [TestCase("id,sentAt")]
    [TestCase("sentAt,,id")]
    [TestCase("-")]
    public void Sort_ShouldRefuse_AnUndeclaredDuplicateMisplacedOrExtraField(string text)
        => Feed.TryParse(text, out _).Should().BeFalse();

    [Test]
    public void RegistrySort_MayMixFieldsAndDirections()
    {
        Registry.TryParse("-registeredAt,displayName", out var sort).Should().BeTrue();

        sort!.Signature.Should().Be("-registeredAt,displayName,id");
    }

    [Test]
    public void Cursor_ShouldRoundTrip_UnderItsOwnOrder()
    {
        var sort = Feed.Parse("-sentAt");
        var sentAt = new DateTime(2026, 10, 29, 12, 0, 0, DateTimeKind.Utc);
        var id = Guid.CreateVersion7();

        var text = PageCursor.Of(sort, [sentAt], id).Encode();

        PageCursor.TryDecode(text, sort, out var cursor).Should().BeTrue();
        cursor!.Id.Should().Be(id);
        cursor.Keys.Single().Deserialize<DateTime>().Should().Be(sentAt);
    }

    [Test]
    public void Cursor_ShouldBeRefused_UnderAnotherOrder()
    {
        var text = PageCursor.Of(Feed.Parse("-sentAt"), [DateTime.UtcNow], Guid.CreateVersion7()).Encode();

        PageCursor.TryDecode(text, Feed.Parse("displayName"), out _).Should().BeFalse();
    }

    [TestCase("not a cursor!")]
    [TestCase("e30")]
    [TestCase("eyJzIjoiLWlkIiwiayI6WzFdLCJpIjoiMDAwMDAwMDAtMDAwMC0wMDAwLTAwMDAtMDAwMDAwMDAwMDAwIn0")]
    public void Cursor_ShouldBeRefused_WhenMalformed(string text)
        => PageCursor.TryDecode(text, Feed.Parse(null), out _).Should().BeFalse();
}
