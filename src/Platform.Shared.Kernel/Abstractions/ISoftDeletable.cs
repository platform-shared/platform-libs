namespace Platform.Shared.Kernel.Abstractions;

/// <summary>
/// An entity whose removal keeps its row: the platform's soft-delete interceptor turns a <c>Remove</c> into
/// <see cref="IsDeleted"/> and <see cref="DeletedAtUtc"/> at the save. Hiding such rows from reads is the service's own
/// query filter, in its mapping.
/// </summary>
public interface ISoftDeletable
{
    /// <summary>Whether the row was removed.</summary>
    bool IsDeleted { get; set; }

    /// <summary>When it was removed (UTC); null while it was not.</summary>
    DateTime? DeletedAtUtc { get; set; }
}
