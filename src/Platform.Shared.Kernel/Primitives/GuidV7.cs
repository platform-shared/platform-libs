namespace Platform.Shared.Kernel.Primitives;

/// <summary>
/// UUIDv7 (RFC 9562): its first 48 bits are the Unix time in milliseconds, so a key made in a later millisecond sorts
/// later and an index of keys grows at its end; the keys of one millisecond are in no order (random bits follow the
/// time) — a test that needs an order gives each key its own time (<see cref="NewGuid(DateTimeOffset)"/>).
/// </summary>
public static class GuidV7
{
    /// <summary>A UUIDv7 of the current time: every entity's primary key is made by it.</summary>
    public static Guid NewGuid() => Guid.CreateVersion7();

    /// <summary>A UUIDv7 of <paramref name="timestamp"/> — a key whose order a test knows.</summary>
    public static Guid NewGuid(DateTimeOffset timestamp) => Guid.CreateVersion7(timestamp);
}
