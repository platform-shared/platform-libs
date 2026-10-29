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

    /// <summary>The shortest text search (<c>q</c>): one character matches nearly everything and no index helps.</summary>
    public const int MinSearchLength = 2;

    /// <summary>The longest text search (<c>q</c>).</summary>
    public const int MaxSearchLength = 100;
}
