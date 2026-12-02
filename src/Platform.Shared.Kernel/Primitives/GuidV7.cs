namespace Platform.Shared.Kernel.Primitives;

/// <summary>
/// UUIDv7 (RFC 9562): its first 48 bits are the Unix time in milliseconds, so a key made later sorts later and an
/// index of keys grows at its end.
/// </summary>
public static class GuidV7
{
    /// <summary>A UUIDv7 of the current time: every entity's primary key is made by it.</summary>
    public static Guid NewGuid() => Guid.CreateVersion7();

    /// <summary>A UUIDv7 of <paramref name="timestamp"/> — a key whose order a test knows.</summary>
    public static Guid NewGuid(DateTimeOffset timestamp) => Guid.CreateVersion7(timestamp);
}
