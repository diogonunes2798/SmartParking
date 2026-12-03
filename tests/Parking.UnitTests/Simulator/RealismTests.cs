using Parking.Simulator.Generation;
using Parking.Simulator.Profiles;

namespace Parking.UnitTests.Simulator;

/// <summary>The properties of report section 7.1.3 the generator must have (F5-6A).</summary>
public sealed class RealismTests
{
    /// <summary>A Monday.</summary>
    private static readonly DateTimeOffset Start = new(2027, 1, 4, 0, 0, 0, TimeSpan.Zero);

    private static DemandProfile Profile(int days, int zones = 10) => DemandProfiles.Generate(new ProfileOptions(42, Start, days, zones));

    [Fact]
    public void OccupancyPerMille_HourAfterALargeEvent_IsTheReleaseTarget()
    {
        var profile = Profile(120);
        var large = profile.LargeEvents[0];

        Assert.Equal(400, profile.OccupancyPerMille(large.Zone, large.End));
        Assert.Equal(400, profile.OccupancyPerMille(large.Zone, large.End.AddMinutes(59)));
        var later = large.End.AddHours(1);
        Assert.Equal(profile.Zones[large.Zone].Curve(later.DayOfWeek)[later.Hour], profile.OccupancyPerMille(large.Zone, later));
    }

    [Fact]
    public void Events_EndOfALargeEvent_FreeHundredsOfSlotsWithinMinutes()
    {
        var quiet = Profile(1) with { LargeEvents = [] };
        var leisure = quiet.Zones.First(zone => zone.Kind == ZoneKind.Leisure).Zone;
        var end = Start.AddHours(21);
        var crowded = quiet with { LargeEvents = [new LargeEvent(leisure, Start.AddHours(18), end, 950)] };
        var slots = ProfiledSlots.Synthetic(seed: 42, count: 5000, zones: 10);
        var inZone = slots.Where(s => s.Zone == leisure).Select(s => s.Slot.SlotId).ToHashSet();
        var interval = ReportOptions.ForRate(seed: 42, slots: 5000, eventsPerSecond: 17).ReportInterval;

        var reports = ProfiledHistory.Events(crowded, slots, ReportOptions.ForRate(42, 5000, 17))
            .Where(e => inZone.Contains(e.SlotId) && e.OccurredAt >= end - interval && e.OccurredAt < end + interval)
            .ToLookup(e => e.SlotId);

        var freed = reports.Count(slot =>
            slot.Any(e => e.OccurredAt < end && e.Type == OccupancyStates.Occupied)
            && slot.Any(e => e.OccurredAt >= end && e.Type == OccupancyStates.Free));
        Assert.Equal(500, inZone.Count);
        Assert.True(freed >= 200, $"{freed} slots freed");
    }

    [Fact]
    public void Events_AWeek_GiveAboutSixOccupationsPerSlotAndDay()
    {
        var slots = ProfiledSlots.Synthetic(seed: 7, count: 600, zones: 10);
        var occupied = new Dictionary<Guid, bool>();
        var occupations = 0;

        foreach (var report in ProfiledHistory.Events(Profile(7), slots, ReportOptions.ForRate(7, 5000, 17)))
        {
            var now = report.Type == OccupancyStates.Occupied;
            if (now && occupied.TryGetValue(report.SlotId, out var before) && !before)
            {
                occupations++;
            }

            occupied[report.SlotId] = now;
        }

        Assert.InRange(occupations / (600.0 * 7), 5.4, 6.6);
    }

    [Theory]
    [InlineData("8.5", 30_600)]
    [InlineData("17", 61_200)]
    [InlineData("170", 612_000)]
    public void ForRate_AnHour_GivesThatManyEventsPerSecond(string rate, int expected)
    {
        var perSecond = decimal.Parse(rate, System.Globalization.CultureInfo.InvariantCulture);
        var slots = ProfiledSlots.Synthetic(seed: 42, count: 5000, zones: 10);

        var count = ProfiledHistory
            .Events(Profile(1), slots, ReportOptions.ForRate(42, 5000, perSecond) with { Duration = TimeSpan.FromHours(1) })
            .Count();

        Assert.InRange(count, expected * 0.995, expected * 1.005);
    }

    [Fact]
    public void Events_AtPeakRate_AreSpreadEvenlyInTime()
    {
        var slots = ProfiledSlots.Synthetic(seed: 42, count: 5000, zones: 10);

        var perSecond = ProfiledHistory
            .Events(Profile(1), slots, ReportOptions.ForRate(42, 5000, 170) with { Duration = TimeSpan.FromMinutes(5) })
            .CountBy(e => (int)(e.OccurredAt - Start).TotalSeconds)
            .ToDictionary();

        // Every whole second of the window, away from its two ends.
        Assert.All(Enumerable.Range(30, 240), second => Assert.InRange(perSecond.GetValueOrDefault(second), 110, 230));
    }
}
