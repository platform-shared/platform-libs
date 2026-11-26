namespace Platform.Shared.Infrastructure.Persistence;

/// <summary>
/// What the platform maps on every DbContext by itself (<c>UsePlatformNpgsql</c>, an EF Core convention), so no entity's
/// configuration repeats it: an aggregate root's concurrency token, an auditable entity's "who" bound.
/// </summary>
public static class PlatformMapping
{
    /// <summary>
    /// The shadow property every aggregate's optimistic concurrency reads: PostgreSQL's system column <c>xmin</c>, the
    /// id of the transaction that last wrote the row — a save of a row changed since it was read fails.
    /// </summary>
    public const string ConcurrencyToken = "xmin";

    /// <summary>The longest "who" an auditable entity records (<c>CreatedBy</c>, <c>UpdatedBy</c>): an account's id.</summary>
    public const int AuditActorMaxLength = 100;
}
