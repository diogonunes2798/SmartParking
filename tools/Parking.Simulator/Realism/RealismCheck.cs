using System.Globalization;
using Parking.Simulator.Generation;
using Parking.Simulator.Profiles;

namespace Parking.Simulator.Realism;

/// <summary>
/// Checks the generated data against report section 7.1.3 with the criteria of decision F5-6: events
/// per day, mean and peak rate, the daily occupancy curve per zone, the release after a large event
/// and the occupations per slot and day. The curves are the project's own, so C4 checks that the
/// data follow them, not that they match a real city.
/// </summary>
internal static class RealismCheck
{
    private const int Slots = 5000;
    private const int Zones = 10;
    private const int NominalDays = 7;
    private const int HistoryDays = 120;

    /// <summary>A Monday.</summary>
    private static readonly DateTimeOffset Start = new(2027, 1, 4, 0, 0, 0, TimeSpan.Zero);

    private static readonly string[] DayTypes = ["weekday", "saturday", "sunday"];

    /// <summary>E1, E2 and E3 (spec section 12).</summary>
    private static readonly decimal[] LoadRates = [8.5m, 17m, 170m];

    public static RealismReport Run(int seed, string commit, bool uncommitted, CancellationToken cancellationToken)
    {
        var slots = ProfiledSlots.Synthetic(seed, Slots, Zones);
        var zoneOfSlot = slots.ToDictionary(s => s.Slot.SlotId, s => s.Zone);
        var profile = DemandProfiles.Generate(new ProfileOptions(seed, Start, NominalDays, Zones));
        var nominal = ReportOptions.ForRate(seed, Slots, 17);

        var perDay = new long[NominalDays];
        var occupations = new OccupationMeter();
        var release = new ReleaseMeter(profile.LargeEvents, zoneOfSlot, nominal.ReportInterval);
        // Reports and occupied reports per zone, day type and hour, outside large events and their aftermath.
        var all = new long[Zones, 3, 24];
        var occupied = new long[Zones, 3, 24];
        foreach (var report in ProfiledHistory.Events(profile, slots, nominal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var isOccupied = report.Type == OccupancyStates.Occupied;
            var zone = zoneOfSlot[report.SlotId];
            var utc = report.OccurredAt.UtcDateTime;
            perDay[(report.OccurredAt - Start).Days]++;
            occupations.Add(report.SlotId, isOccupied, report.OccurredAt);
            release.Add(report.SlotId, isOccupied, report.OccurredAt);
            if (!TouchedByLargeEvent(profile, zone, report.OccurredAt))
            {
                var dayType = utc.DayOfWeek switch { DayOfWeek.Saturday => 1, DayOfWeek.Sunday => 2, _ => 0 };
                all[zone, dayType, utc.Hour]++;
                occupied[zone, dayType, utc.Hour] += isOccupied ? 1 : 0;
            }
        }

        var curves = Curves(profile, all, occupied);
        var (history, historyOccupations) = History(seed, slots, cancellationToken);
        var rates = LoadRates.Select(rate => HourRate(seed, slots, rate, cancellationToken)).ToArray();
        var perSlotAndDay = occupations.Occupations / (double)(Slots * NominalDays);
        var freed = release.Freed.OrderBy(f => f.Key.End).ThenBy(f => f.Key.Zone).Select(f => f.Value).ToList();

        List<Criterion> criteria =
        [
            new("C1", "each nominal day has 1 440 000 events +/- 3 %",
                Text($"{perDay.Min()} to {perDay.Max()}"), perDay.All(n => Within(n, 1_440_000, 0.03))),
            new("C2", "each history day has 144 000 events +/- 1 %",
                Text($"{history.Min()} to {history.Max()}"), history.All(n => Within(n, 144_000, 0.01))),
            new("C3", "E1, E2 and E3 give 8.5, 17 and 170 events/s +/- 0.5 %, and peak is 10 x mean +/- 1 %",
                Text($"{rates[0]:0.000}, {rates[1]:0.000}, {rates[2]:0.000}; peak/mean {rates[2] / rates[1]:0.000}"),
                Within(rates[0], 8.5, 0.005) && Within(rates[1], 17, 0.005) && Within(rates[2], 170, 0.005) && Within(rates[2] / rates[1], 10, 0.01)),
            new("C4", "every zone and day type: correlation >= 0.90 and mean absolute deviation <= 80 per mille",
                Text($"lowest correlation {curves.Min(c => c.Correlation):0.000}; largest deviation {curves.Max(c => c.MeanAbsoluteDeviation):0.0}"),
                curves.All(c => c.Correlation >= 0.90 && c.MeanAbsoluteDeviation <= 80)),
            new("C5", "every large event frees at least 200 slots of its zone within one interval",
                freed.Count == 0 ? "no large event in the window" : Text($"{freed.Count} events, {freed.Min()} to {freed.Max()} slots"),
                freed.Count > 0 && freed.All(n => n >= 200)),
            new("C6", "6 occupations per slot and day +/- 10 %",
                Text($"{perSlotAndDay:0.000}"), Within(perSlotAndDay, 6, 0.10)),
        ];

        return new RealismReport(
            seed, commit, uncommitted, criteria, perDay, history, perSlotAndDay, occupations.MeanDuration.TotalMinutes,
            historyOccupations, freed, curves);
    }

    private static (long[] PerDay, double OccupationsPerSlotAndDay) History(
        int seed, IReadOnlyList<ProfiledSlot> slots, CancellationToken cancellationToken)
    {
        var profile = DemandProfiles.Generate(new ProfileOptions(seed, Start, HistoryDays, Zones));
        var perDay = new long[HistoryDays];
        var occupations = new OccupationMeter();
        foreach (var report in ProfiledHistory.Events(profile, slots, new ReportOptions(seed, TimeSpan.FromSeconds(3000))))
        {
            cancellationToken.ThrowIfCancellationRequested();
            perDay[(report.OccurredAt - Start).Days]++;
            occupations.Add(report.SlotId, report.Type == OccupancyStates.Occupied, report.OccurredAt);
        }

        return (perDay, occupations.Occupations / (double)(Slots * HistoryDays));
    }

    private static double HourRate(int seed, IReadOnlyList<ProfiledSlot> slots, decimal rate, CancellationToken cancellationToken)
    {
        var profile = DemandProfiles.Generate(new ProfileOptions(seed, Start, 1, Zones));
        var options = ReportOptions.ForRate(seed, Slots, rate) with { Duration = TimeSpan.FromHours(1) };
        long count = 0;
        foreach (var _ in ProfiledHistory.Events(profile, slots, options))
        {
            cancellationToken.ThrowIfCancellationRequested();
            count++;
        }

        return count / 3600.0;
    }

    private static List<CurveRow> Curves(DemandProfile profile, long[,,] all, long[,,] occupied)
    {
        var rows = new List<CurveRow>();
        foreach (var zone in profile.Zones)
        {
            for (var dayType = 0; dayType < DayTypes.Length; dayType++)
            {
                var curve = dayType switch { 1 => zone.Saturday, 2 => zone.Sunday, _ => zone.Weekday };
                // Hours wholly taken by large events have no reports to compare.
                int[] hours = [.. Enumerable.Range(0, 24).Where(h => all[zone.Zone, dayType, h] > 0)];
                double[] measured = [.. hours.Select(h => 1000.0 * occupied[zone.Zone, dayType, h] / all[zone.Zone, dayType, h])];
                double[] target = [.. hours.Select(h => (double)curve[h])];
                var (correlation, deviation) = CurveFit.Compare(measured, target);
                rows.Add(new CurveRow(zone.Zone, zone.Kind.ToString(), DayTypes[dayType], correlation, deviation, measured, target));
            }
        }

        return rows;
    }

    private static bool TouchedByLargeEvent(DemandProfile profile, int zone, DateTimeOffset at) =>
        profile.LargeEvents.Any(large => large.Zone == zone && at >= large.Start && at < large.End + DemandProfile.Aftermath);

    private static bool Within(double value, double expected, double tolerance) => Math.Abs(value - expected) <= expected * tolerance;

    private static string Text(FormattableString value) => value.ToString(CultureInfo.InvariantCulture);
}
