using System.Globalization;
using Parking.Simulator.Generation;

namespace Parking.Seeder;

/// <summary>
/// Where each slot position sits in the catalogue. Ids are new in every build, so the position is
/// written in the park's name and the slot's code. Position i is in zone i % zones, as in the
/// generator's synthetic slots, so the loaded history is the one the realism check measured.
/// </summary>
internal static class CatalogueLayout
{
    public static string ParkName(int zone, int park) =>
        string.Create(CultureInfo.InvariantCulture, $"Park Z{zone:D2}-P{park:D3}");

    public static string SlotCode(int slot) => string.Create(CultureInfo.InvariantCulture, $"S-{slot:D4}");

    public static int Position(int zones, int slotsPerPark, string parkName, string slotCode)
    {
        var zone = int.Parse(parkName.AsSpan(6, 2), CultureInfo.InvariantCulture);
        var park = int.Parse(parkName.AsSpan(10, 3), CultureInfo.InvariantCulture);
        var slot = int.Parse(slotCode.AsSpan(2), CultureInfo.InvariantCulture);
        return (((park * slotsPerPark) + slot) * zones) + zone;
    }

    /// <summary>The zone ids of a seed: the caller of a park chooses its zone.</summary>
    public static IReadOnlyList<Guid> ZoneIds(int seed, int zones)
    {
        var random = new SplitMix64(unchecked((ulong)(long)seed) ^ 0x20E5_20E5_20E5_20E5UL);
        return [.. Enumerable.Range(0, zones).Select(_ => random.NextGuidV8())];
    }
}
