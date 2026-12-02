namespace Platform.Shared.Kernel.Abstractions;

/// <summary>
/// An entity whose rows record when and by whom they were made and last changed — set by the platform's auditable
/// interceptor at every save.
/// </summary>
public interface IAuditable
{
    /// <summary>The longest "who" a row records (<see cref="CreatedBy"/>, <see cref="UpdatedBy"/>): an account's id.</summary>
    const int ActorMaxLength = 100;

    /// <summary>When the row was made (UTC), by the registered clock.</summary>
    DateTime CreatedAtUtc { get; set; }

    /// <summary>The account that made the row; null with no caller (a consumer, a job).</summary>
    string? CreatedBy { get; set; }

    /// <summary>When the row was last changed (UTC) — at its making, the same as <see cref="CreatedAtUtc"/>.</summary>
    DateTime UpdatedAtUtc { get; set; }

    /// <summary>The account that changed the row last; null with no caller (a consumer, a job).</summary>
    string? UpdatedBy { get; set; }
}
