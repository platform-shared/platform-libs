namespace Platform.Shared.Kernel.Primitives;

/// <summary>
/// Centralized GUID factory. Generates UUIDv7 (RFC 9562) for all entity primary keys.
/// UUIDv7 is timestamp-ordered (first 48 bits = Unix ms) to prevent B-tree index fragmentation in PostgreSQL.
/// Never use Guid.NewGuid() (UUIDv4) for database keys.
/// </summary>
public static class GuidV7
{
    /// <summary>
    /// Creates a new UUIDv7. Uses .NET 9's native Guid.CreateVersion7().
    /// </summary>
    public static Guid NewGuid() => Guid.CreateVersion7();

    /// <summary>
    /// Creates a new UUIDv7 from a specific timestamp (for testing/backfill).
    /// </summary>
    public static Guid NewGuid(DateTimeOffset timestamp) => Guid.CreateVersion7(timestamp);
}
