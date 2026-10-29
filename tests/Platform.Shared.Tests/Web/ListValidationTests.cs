using FluentAssertions;
using FluentValidation;
using NUnit.Framework;
using Platform.Shared.Kernel.Paging;
using Platform.Shared.Web;

namespace Platform.Shared.Tests.Web;

/// <summary>
/// A list request the client sent wrong is a 400 under the field it sent — never a 500 from the database
/// (<c>page=0</c> once became <c>OFFSET -n</c>): bounds of the page, an undeclared sort, a cursor of another list
/// or order, both cursors at once, a too short search.
/// </summary>
[TestFixture]
public class ListValidationTests
{
    private static readonly ListSortSpec Sorts = new(["sentAt"], "-id");

    private sealed record FeedQuery(Guid ConversationId, CursorPageRequest Page, string? Q);

    private sealed record RegistryQuery(OffsetPageRequest Page);

    private sealed class FeedQueryValidator : AbstractValidator<FeedQuery>
    {
        public FeedQueryValidator()
        {
            Include(new CursorPageRules<FeedQuery>(q => q.Page, Sorts));
            RuleFor(q => q.Q).ValidSearch().OverridePropertyName("q");
        }
    }

    private sealed class RegistryQueryValidator : AbstractValidator<RegistryQuery>
    {
        public RegistryQueryValidator() => Include(new OffsetPageRules<RegistryQuery>(q => q.Page, Sorts));
    }

    private static IEnumerable<(string Field, string Code)> Errors(FeedQuery query)
        => new FeedQueryValidator().Validate(query).Errors.Select(e => (e.PropertyName, e.ErrorCode));

    [Test]
    public void AValidFeedRequest_ShouldPass()
    {
        var cursor = PageCursor.Of(Sorts.Parse("-sentAt"), [DateTime.UtcNow], Guid.CreateVersion7()).Encode();

        Errors(new FeedQuery(Guid.Empty, new CursorPageRequest(20, Before: cursor, Sort: "-sentAt"), "ab")).Should().BeEmpty();
    }

    [TestCase(0)]
    [TestCase(101)]
    public void Limit_OutOfBounds_ShouldBeRefusedUnderLimit(int limit)
        => Errors(new FeedQuery(Guid.Empty, new CursorPageRequest(limit), null)).Should().ContainSingle()
            .Which.Field.Should().Be("limit");

    [Test]
    public void UndeclaredSort_ShouldBeRefusedUnderSort()
        => Errors(new FeedQuery(Guid.Empty, new CursorPageRequest(Sort: "passwordHash"), null)).Should()
            .Equal(("sort", ListValidationCodes.SortNotAllowed));

    [Test]
    public void CursorOfAnotherOrder_ShouldBeRefusedUnderBefore()
    {
        var cursor = PageCursor.Of(Sorts.Parse("-sentAt"), [DateTime.UtcNow], Guid.CreateVersion7()).Encode();

        Errors(new FeedQuery(Guid.Empty, new CursorPageRequest(Before: cursor), null)).Should()
            .Equal(("before", ListValidationCodes.InvalidCursor));
    }

    [Test]
    public void BothCursors_ShouldBeRefusedUnderAfter()
    {
        var cursor = PageCursor.Of(Sorts.Parse(null), [], Guid.CreateVersion7()).Encode();

        Errors(new FeedQuery(Guid.Empty, new CursorPageRequest(Before: cursor, After: cursor), null)).Should()
            .Equal(("after", ListValidationCodes.InvalidCursor));
    }

    [Test]
    public void TooShortSearch_ShouldBeRefusedUnderQ()
        => Errors(new FeedQuery(Guid.Empty, new CursorPageRequest(), "a")).Should().ContainSingle()
            .Which.Field.Should().Be("q");

    [TestCase(0, 25, "page")]
    [TestCase(1, 0, "pageSize")]
    [TestCase(1, 101, "pageSize")]
    public void RegistryPage_OutOfBounds_ShouldBeRefusedUnderItsField(int page, int pageSize, string field)
        => new RegistryQueryValidator().Validate(new RegistryQuery(new OffsetPageRequest(page, pageSize))).Errors
            .Should().ContainSingle().Which.PropertyName.Should().Be(field);
}
