namespace Platform.Shared.Kernel.Abstractions;

/// <summary>
/// Opt-in interface for entities that require audit tracking.
/// The infrastructure layer (SaveChangesInterceptor) automatically sets these fields.
/// </summary>
public interface IAuditable
{
    DateTime CreatedAtUtc { get; set; }
    string? CreatedBy { get; set; }
    DateTime UpdatedAtUtc { get; set; }
    string? UpdatedBy { get; set; }
}
