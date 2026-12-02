namespace Platform.Shared.Web;

/// <summary>
/// Standardized paginated response wrapper. Includes navigation metadata.
/// </summary>
public sealed record PageResult<T>
{
    public IReadOnlyList<T> Items { get; init; } = [];

    /// <summary>The page's number, from 1.</summary>
    public int Page { get; init; }

    /// <summary>Rows per page, at least 1: <see cref="TotalPages"/> divides by it.</summary>
    public int PageSize { get; init; }

    public long TotalItems { get; init; }
    public int TotalPages => (int)Math.Ceiling((double)TotalItems / PageSize);
    public bool HasPrevious => Page > 1;
    public bool HasNext => Page < TotalPages;

    /// <summary>
    /// Creates a page result from items and total count.
    /// </summary>
    public static PageResult<T> Create(IReadOnlyList<T> items, long totalItems, int page, int pageSize) =>
        new() { Items = items, TotalItems = totalItems, Page = page, PageSize = pageSize };
}
