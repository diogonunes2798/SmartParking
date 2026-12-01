using System.Buffers.Binary;

namespace Parking.Simulator.Generation;

/// <summary>
/// SplitMix64 (Steele, Lea and Flood, 2014). Used instead of <see cref="Random"/>, whose seeded
/// algorithm .NET does not promise to keep across versions: a recorded seed must reproduce the
/// same events on any runtime and platform. Only integer arithmetic and exact comparisons are
/// derived from it, so the output is bit-identical on every platform.
/// </summary>
internal sealed class SplitMix64(ulong seed)
{
    private ulong state = seed;

    public ulong NextUInt64()
    {
        var z = state += 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    /// <summary>Uniform in [0, 1), from the top 53 bits.</summary>
    public double NextDouble() => (NextUInt64() >> 11) * (1.0 / (1UL << 53));

    /// <summary>Uniform in [1, maxInclusive].</summary>
    public long NextInclusive(long maxInclusive)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxInclusive, 1);
        return 1 + (long)(NextUInt64() % (ulong)maxInclusive);
    }

    /// <summary>
    /// A UUID version 8 (RFC 9562, section 5.8: application-defined layout) filled from the
    /// generator, so event ids follow the seed (decision F3-D5).
    /// </summary>
    public Guid NextGuidV8()
    {
        Span<byte> bytes = stackalloc byte[16];
        BinaryPrimitives.WriteUInt64BigEndian(bytes, NextUInt64());
        BinaryPrimitives.WriteUInt64BigEndian(bytes[8..], NextUInt64());
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x80);
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
        return new Guid(bytes, bigEndian: true);
    }
}
