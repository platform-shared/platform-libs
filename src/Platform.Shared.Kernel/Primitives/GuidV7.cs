using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Platform.Shared.Kernel.Primitives;

/// <summary>
/// UUIDv7 (RFC 9562): its first 48 bits are the Unix time in milliseconds, the next 12 count the keys this process made
/// within that millisecond (the RFC's monotonic counter), the rest are random — so a key the process makes later sorts
/// later, by .NET's order and by a database's alike, and an index of keys grows at its end. Keys of two processes made
/// within one millisecond are in no order between them.
/// </summary>
public static class GuidV7
{
    // The counter starts at a random value in its lower half each millisecond, so a key does not tell how many came
    // before it and at least 2 048 more fit; past its end the next millisecond is taken, and a clock that steps back is
    // held where it was — either way the next key still sorts later.
    private const int CounterMax = 0xFFF;
    private const int CounterStartMax = 0x7FF;

    private static readonly Lock Gate = new();
    private static long _milliseconds;
    private static int _counter;

    /// <summary>A UUIDv7 of the current time, later than every key this process made before it: every entity's primary key is made by it.</summary>
    public static Guid NewGuid()
    {
        long milliseconds;
        int counter;
        lock (Gate)
        {
            var now = TimeProvider.System.GetUtcNow().ToUnixTimeMilliseconds();
            if (now > _milliseconds)
            {
                _milliseconds = now;
                _counter = RandomNumberGenerator.GetInt32(CounterStartMax + 1);
            }
            else if (++_counter > CounterMax)
            {
                _milliseconds++;
                _counter = RandomNumberGenerator.GetInt32(CounterStartMax + 1);
            }

            milliseconds = _milliseconds;
            counter = _counter;
        }

        Span<byte> bytes = stackalloc byte[16];
        RandomNumberGenerator.Fill(bytes[8..]);
        BinaryPrimitives.WriteInt64BigEndian(bytes, milliseconds << 16);
        bytes[6] = (byte)(0x70 | (counter >> 8));
        bytes[7] = (byte)counter;
        bytes[8] = (byte)(0x80 | (bytes[8] & 0x3F));
        return new Guid(bytes, bigEndian: true);
    }

    /// <summary>A UUIDv7 of <paramref name="timestamp"/> — a key whose order a test knows; its other bits are random.</summary>
    public static Guid NewGuid(DateTimeOffset timestamp) => Guid.CreateVersion7(timestamp);
}
