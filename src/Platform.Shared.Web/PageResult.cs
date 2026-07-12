namespace Platform.Shared.Web;

/// <summary>
/// Standardized paginated response wrapper.
/// </summary>
public sealed record PageResult<T>
{
    public IReadOnlyList<T> Items { get; init; } = Array.Empty<T>();
    public int Page { get; init; }
    public int PageSize { get; init; }
    public long TotalItems { get; init; }
    public int TotalPages => (int)Math.Ceiling((double)TotalItems / PageSize);
    public bool HasPrevious => Page > 1;
    public bool HasNext => Page < TotalPages;

    public static PageResult<T> Create(IReadOnlyList<T> items, long totalItems, int page, int pageSize)
    {
        return new PageResult<T>
        {
            Items = items,
            TotalItems = totalItems,
            Page = page,
            PageSize = pageSize
        };
    }
}