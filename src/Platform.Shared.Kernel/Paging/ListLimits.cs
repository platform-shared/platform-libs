namespace Platform.Shared.Kernel.Paging;

/// <summary>The bounds every list request is held to (one place, so every list answers the same way).</summary>
public static class ListLimits
{
    /// <summary>The most items one page of a feed or a registry may carry.</summary>
    public const int MaxLimit = 100;

    /// <summary>A feed's page size when the client names none.</summary>
    public const int DefaultLimit = 50;

    /// <summary>A registry's page size when the client names none.</summary>
    public const int DefaultPageSize = 25;

    /// <summary>
    /// The shortest text search (<c>q</c>). A "contains" search runs on a trigram index, and a pattern shorter than three
    /// characters gives it no trigram to look up — the index would be read whole; one or two characters also match
    /// nearly everything.
    /// </summary>
    public const int MinSearchLength = 3;

    /// <summary>The longest text search (<c>q</c>).</summary>
    public const int MaxSearchLength = 100;
}

/// <summary>The error codes of a list request the client sent wrong (each reported under the field it sent).</summary>
public static class ListErrorCodes
{
    /// <summary><c>sort</c> names a field the resource does not declare, a field twice, or too many fields.</summary>
    public const string SortNotAllowed = "Validation.SortNotAllowed";

    /// <summary><c>before</c> / <c>after</c> is not a cursor of this list in this order, or both are sent.</summary>
    public const string InvalidCursor = "Validation.InvalidCursor";
}
