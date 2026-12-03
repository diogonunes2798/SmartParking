using Parking.Simulator.Generation;

namespace Parking.Simulator.Profiles;

/// <summary>
/// Builds the demand profiles from a seed, with integer arithmetic only, so the same seed gives the
/// same profiles on every platform. The base curves and the large event figures are choices of this
/// project, not measurements; their realism is checked in F5 step 6.
/// </summary>
internal static class DemandProfiles
{
    /// <summary>The most a zone's hour differs from the base curve of its kind, in per mille.</summary>
    private const int Noise = 40;

    private const int LargeEventPerMille = 950;
    private const int LargeEventHours = 3;

    /// <summary>On average one large event a week in each leisure zone.</summary>
    private const int LargeEventOneDayIn = 7;

    // Per mille of occupied slots for UTC hours 0 to 23.
    private static readonly int[] CommercialWeekday = [80, 60, 50, 50, 60, 100, 200, 400, 650, 800, 850, 850, 800, 800, 820, 800, 750, 650, 500, 350, 250, 200, 150, 100];
    private static readonly int[] CommercialSaturday = [80, 60, 50, 50, 50, 70, 100, 180, 300, 450, 560, 620, 600, 600, 610, 600, 550, 480, 400, 320, 250, 200, 150, 100];
    private static readonly int[] CommercialSunday = [70, 60, 50, 50, 50, 50, 70, 90, 130, 180, 220, 260, 280, 280, 300, 300, 280, 250, 220, 190, 160, 130, 100, 80];
    private static readonly int[] ResidentialWeekday = [850, 870, 880, 880, 870, 840, 760, 640, 520, 470, 450, 450, 460, 460, 450, 460, 500, 580, 680, 750, 780, 800, 820, 840];
    private static readonly int[] ResidentialSaturday = [830, 850, 860, 860, 860, 850, 830, 800, 760, 710, 670, 650, 660, 660, 650, 650, 670, 700, 720, 720, 730, 750, 780, 810];
    private static readonly int[] ResidentialSunday = [840, 860, 870, 870, 870, 860, 850, 830, 800, 750, 710, 690, 700, 700, 690, 690, 710, 740, 780, 800, 820, 830, 840, 840];
    private static readonly int[] LeisureWeekday = [200, 150, 100, 80, 80, 80, 90, 120, 180, 250, 300, 380, 480, 450, 380, 350, 380, 450, 550, 650, 700, 650, 500, 320];
    private static readonly int[] LeisureSaturday = [350, 280, 200, 120, 100, 90, 90, 120, 200, 320, 450, 550, 650, 680, 660, 650, 650, 680, 720, 800, 850, 820, 700, 500];
    private static readonly int[] LeisureSunday = [400, 300, 200, 120, 100, 90, 90, 120, 200, 320, 450, 560, 660, 700, 680, 650, 600, 550, 500, 450, 400, 330, 260, 180];

    public static DemandProfile Generate(ProfileOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.Days);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.Zones);

        var random = new SplitMix64(unchecked((ulong)(long)options.Seed));
        var kinds = Shuffle(Enum.GetValues<ZoneKind>(), random);
        var start = new DateTimeOffset(options.Start.UtcDateTime.Date, TimeSpan.Zero);

        List<ZoneProfile> zones = [];
        for (var zone = 0; zone < options.Zones; zone++)
        {
            var kind = kinds[zone % kinds.Length];
            var (weekday, saturday, sunday) = kind switch
            {
                ZoneKind.Commercial => (CommercialWeekday, CommercialSaturday, CommercialSunday),
                ZoneKind.Residential => (ResidentialWeekday, ResidentialSaturday, ResidentialSunday),
                _ => (LeisureWeekday, LeisureSaturday, LeisureSunday),
            };
            zones.Add(new ZoneProfile(zone, kind, Vary(weekday, random), Vary(saturday, random), Vary(sunday, random)));
        }

        List<LargeEvent> largeEvents = [];
        for (var day = 0; day < options.Days; day++)
        {
            foreach (var zone in zones.Where(zone => zone.Kind == ZoneKind.Leisure))
            {
                var happens = random.NextInclusive(LargeEventOneDayIn) == 1;
                var hour = 17 + (int)random.NextInclusive(3);
                if (happens)
                {
                    var from = start.AddDays(day).AddHours(hour);
                    largeEvents.Add(new LargeEvent(zone.Zone, from, from.AddHours(LargeEventHours), LargeEventPerMille));
                }
            }
        }

        return new DemandProfile(options.Seed, start, options.Days, zones, largeEvents);
    }

    private static List<int> Vary(int[] curve, SplitMix64 random) =>
        [.. curve.Select(value => Math.Clamp(value - Noise - 1 + (int)random.NextInclusive((2 * Noise) + 1), 0, 1000))];

    /// <summary>Fisher-Yates.</summary>
    private static T[] Shuffle<T>(T[] items, SplitMix64 random)
    {
        for (var i = items.Length - 1; i > 0; i--)
        {
            var j = (int)random.NextInclusive(i + 1) - 1;
            (items[i], items[j]) = (items[j], items[i]);
        }

        return items;
    }
}
