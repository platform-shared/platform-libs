namespace Platform.Shared.Kernel.Paging;

/// <summary>
/// A page of a feed — a list that changes while it is read (messages, my orders, an audit trail): up to
/// <see cref="Limit"/> items after the start, or <see cref="Before"/> / <see cref="After"/> a cursor — items whose
/// sort key is smaller / greater than the cursor's — in the order <see cref="Sort"/> names (JSON:API style,
/// <c>-sentAt</c>). New rows do not shift the pages: no duplicates, no gaps.
/// </summary>
public sealed record CursorPageRequest(
    int Limit = ListLimits.DefaultLimit,
    string? Before = null,
    string? After = null,
    string? Sort = null);

/// <summary>
/// A page of a registry — an admin table where "go to page N" and the total matter: page <see cref="Page"/>
/// (from 1) of <see cref="PageSize"/> items in the order <see cref="Sort"/> names.
/// </summary>
public sealed record OffsetPageRequest(
    int Page = 1,
    int PageSize = ListLimits.DefaultPageSize,
    string? Sort = null)
{
    /// <summary>How many items the earlier pages hold.</summary>
    public int Skip => (Page - 1) * PageSize;
}

/// <summary>One page of a feed — a list that changes while it is read, read on by cursor.</summary>
/// <param name="Items">The page's items, in the list's order.</param>
/// <param name="NextCursor">
/// The cursor to read on in the same direction, sent in the same parameter — on a first page of a descending list it is
/// <c>before</c>, of an ascending one <c>after</c>; null when nothing more comes, and on an empty page.
/// </param>
/// <param name="HasMore">Whether more items come in that direction.</param>
/// <param name="PreviousCursor">
/// The first item's cursor, to read the other way — a client that reconnects asks <c>after</c> it for what arrived
/// meanwhile; null on an empty page.
/// </param>
public sealed record CursorPage<T>(IReadOnlyList<T> Items, string? NextCursor, bool HasMore, string? PreviousCursor = null)
{
    /// <summary>The same page with every item mapped (an entity to its DTO).</summary>
    public CursorPage<TOut> Map<TOut>(Func<T, TOut> map) => new([.. Items.Select(map)], NextCursor, HasMore, PreviousCursor);
}

/// <summary>One page of a registry — a list read by page number.</summary>
/// <param name="Items">The page's items, in the list's order.</param>
/// <param name="TotalItems">How many rows the whole list holds under its filters, for "page N of M".</param>
public sealed record OffsetPage<T>(IReadOnlyList<T> Items, long TotalItems)
{
    /// <summary>The same page with every item mapped (an entity to its DTO).</summary>
    public OffsetPage<TOut> Map<TOut>(Func<T, TOut> map) => new([.. Items.Select(map)], TotalItems);
}
