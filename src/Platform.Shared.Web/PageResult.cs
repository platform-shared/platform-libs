namespace Platform.Shared.Web;

/// <summary>One page of a registry read by page number, with what a client needs to move between pages.</summary>
/// <param name="Items">The page's rows, at most <c>pageSize</c>.</param>
/// <param name="Page">The page's number, from 1.</param>
/// <param name="PageSize">Rows per page, at least 1.</param>
/// <param name="TotalItems">The rows of every page together, under the request's filters.</param>
/// <param name="TotalPages">The number of pages; 0 for no rows.</param>
/// <param name="HasPrevious">Whether a page comes before this one.</param>
/// <param name="HasNext">Whether a page comes after this one.</param>
public sealed record PageResult<T>(
    IReadOnlyList<T> Items,
    int Page,
    int PageSize,
    long TotalItems,
    int TotalPages,
    bool HasPrevious,
    bool HasNext)
{
    /// <summary>The page <paramref name="page"/> of <paramref name="pageSize"/> rows, of <paramref name="totalItems"/> in all.</summary>
    public static PageResult<T> Create(IReadOnlyList<T> items, long totalItems, int page, int pageSize)
    {
        var totalPages = (int)Math.Ceiling((double)totalItems / pageSize);
        return new(items, page, pageSize, totalItems, totalPages, page > 1, page < totalPages);
    }
}
