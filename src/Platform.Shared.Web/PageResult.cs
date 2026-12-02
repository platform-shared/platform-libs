namespace Platform.Shared.Web;

/// <summary>One page of a registry read by page number, with what a client needs to move between pages.</summary>
public sealed record PageResult<T>
{
    /// <summary>The page's rows, at most <see cref="PageSize"/>.</summary>
    public IReadOnlyList<T> Items { get; init; } = [];

    /// <summary>The page's number, from 1.</summary>
    public int Page { get; init; }

    /// <summary>Rows per page, at least 1: <see cref="TotalPages"/> divides by it.</summary>
    public int PageSize { get; init; }

    /// <summary>The rows of every page together, under the request's filters.</summary>
    public long TotalItems { get; init; }

    /// <summary>The number of pages; 0 for no rows.</summary>
    public int TotalPages => (int)Math.Ceiling((double)TotalItems / PageSize);

    /// <summary>Whether a page comes before this one.</summary>
    public bool HasPrevious => Page > 1;

    /// <summary>Whether a page comes after this one.</summary>
    public bool HasNext => Page < TotalPages;

    /// <summary>The page <paramref name="page"/> of <paramref name="pageSize"/> rows, of <paramref name="totalItems"/> in all.</summary>
    public static PageResult<T> Create(IReadOnlyList<T> items, long totalItems, int page, int pageSize) =>
        new() { Items = items, TotalItems = totalItems, Page = page, PageSize = pageSize };
}
