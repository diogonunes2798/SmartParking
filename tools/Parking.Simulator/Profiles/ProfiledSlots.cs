using Parking.Simulator.Generation;

namespace Parking.Simulator.Profiles;

/// <summary>Slots with ids derived from a seed, spread evenly over the zones, for runs without a catalogue.</summary>
internal static class ProfiledSlots
{
    public static IReadOnlyList<ProfiledSlot> Synthetic(int seed, int count, int zones)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(zones);

        // Offset from the profile's stream, so ids and curves do not share draws.
        var random = new SplitMix64(unchecked((ulong)(long)seed) ^ 0x5107_5107_5107_5107UL);
        return [.. Enumerable.Range(0, count).Select(i => new ProfiledSlot(new SimulatedSlot(random.NextGuidV8(), random.NextGuidV8()), i % zones))];
    }
}
