namespace Platform.Shared.Kernel.Abstractions;

/// <summary>
/// Opt-in interface for entities that support soft deletion.
/// The infrastructure layer (SaveChangesInterceptor) converts Remove() to a soft delete,
/// and a global query filter excludes soft-deleted records.
/// </summary>
public interface ISoftDeletable
{
    bool IsDeleted { get; set; }
    DateTime? DeletedAtUtc { get; set; }
}
