using Parking.Simulator.Generation;
using Parking.Simulator.Profiles;

namespace Parking.UnitTests.Simulator;

public sealed class ProfiledHistoryTests
{
    /// <summary>A Monday.</summary>
    private static readonly DateTimeOffset Start = new(2027, 1, 4, 0, 0, 0, TimeSpan.Zero);

    private static DemandProfile Profile(int days) => DemandProfiles.Generate(new ProfileOptions(42, Start, days, 3));

    [Theory]
    [InlineData(300, 288)]
    [InlineData(3000, 29)]
    public void Events_OneDay_EverySlotReportsOncePerInterval(int reportSeconds, int perSlot)
    {
        var slots = ProfiledSlots.Synthetic(seed: 42, count: 7, zones: 3);

        var events = ProfiledHistory.Events(Profile(1), slots, new ReportOptions(42, TimeSpan.FromSeconds(reportSeconds))).ToList();

        Assert.All(events.GroupBy(e => e.SlotId), group => Assert.InRange(group.Count(), perSlot - 1, perSlot));
        Assert.Equal(7, events.DistinctBy(e => e.SlotId).Count());
        Assert.Equal(events.Count, events.DistinctBy(e => e.EventId).Count());
        Assert.All(events, e => Assert.InRange(e.OccurredAt, Start, Start.AddDays(1).AddTicks(-1)));
    }

    [Fact]
    public void Events_Delivered_AreInTimeOrder()
    {
        var slots = ProfiledSlots.Synthetic(seed: 42, count: 50, zones: 3);

        var instants = ProfiledHistory.Events(Profile(2), slots, new ReportOptions(42, TimeSpan.FromSeconds(300)))
            .Select(e => e.OccurredAt)
            .ToList();

        Assert.Equal(instants.Order(), instants);
    }

    [Fact]
    public void Events_SameSeedOtherSlotIds_KeepInstantsStatesAndEventIds()
    {
        var first = ProfiledSlots.Synthetic(seed: 1, count: 5, zones: 3);
        var second = ProfiledSlots.Synthetic(seed: 2, count: 5, zones: 3);
        var options = new ReportOptions(42, TimeSpan.FromSeconds(3000));

        static object Shape(SimulatedEvent e) => (e.EventId, e.Type, e.OccurredAt);

        Assert.Equal(
            ProfiledHistory.Events(Profile(3), first, options).Select(Shape),
            ProfiledHistory.Events(Profile(3), second, options).Select(Shape));
    }

    [Fact]
    public void Events_ManySlots_OccupiedShareFollowsTheProfile()
    {
        // One zone-hour of a weekday at night and one at midday; 3 000 slots keep the sampling error under 3 %.
        var profile = Profile(1);
        var slots = ProfiledSlots.Synthetic(seed: 42, count: 9000, zones: 3);
        var zoneOfSlot = slots.ToDictionary(s => s.Slot.SlotId, s => s.Zone);

        var shares = ProfiledHistory.Events(profile, slots, new ReportOptions(42, TimeSpan.FromSeconds(300)))
            .Where(e => e.OccurredAt.Hour is 3 or 12)
            .GroupBy(e => (Zone: zoneOfSlot[e.SlotId], e.OccurredAt.Hour))
            .ToDictionary(g => g.Key, g => g.Count(e => e.Type == OccupancyStates.Occupied) * 1000 / g.Count());

        foreach (var zone in profile.Zones)
        {
            // By 12:00 and 03:00 the state has had hours to follow the curve; 03:00 is near the starting draw.
            Assert.InRange(shares[(zone.Zone, 3)], zone.Weekday[3] - 60, zone.Weekday[3] + 60);
            Assert.InRange(shares[(zone.Zone, 12)], zone.Weekday[12] - 120, zone.Weekday[12] + 120);
        }
    }

    [Fact]
    public void Events_OnASunday_FollowTheSundayCurve()
    {
        var sunday = Start.AddDays(6);
        var profile = DemandProfiles.Generate(new ProfileOptions(42, sunday, 1, 3));
        var commercial = profile.Zones.First(zone => zone.Kind == ZoneKind.Commercial);

        var share = OccupiedShare(profile, commercial.Zone, sunday.AddHours(11));

        Assert.InRange(share, commercial.Sunday[11] - 120, commercial.Sunday[11] + 120);
        Assert.True(share < commercial.Weekday[11] - 300);
    }

    [Fact]
    public void Events_DuringALargeEvent_FillTheZone()
    {
        var quiet = Profile(1) with { LargeEvents = [] };
        var leisure = quiet.Zones.First(zone => zone.Kind == ZoneKind.Leisure).Zone;
        var crowded = quiet with { LargeEvents = [new LargeEvent(leisure, Start.AddHours(18), Start.AddHours(21), 950)] };

        // The last hour of the event: the slots have had two hours to follow it.
        var during = OccupiedShare(crowded, leisure, Start.AddHours(20));
        var without = OccupiedShare(quiet, leisure, Start.AddHours(20));

        Assert.InRange(during, 860, 970);
        Assert.True(during > without + 120);
    }

    [Fact]
    public void Events_Seed42_MatchesRecordedHash()
    {
        // Two weeks: weekends and large events are inside the fixture.
        var profile = Profile(14);
        var slots = ProfiledSlots.Synthetic(seed: 42, count: 3, zones: 3);
        var events = ProfiledHistory.Events(profile, slots, new ReportOptions(42, TimeSpan.FromSeconds(3000))).ToList();
        Assert.Contains(events, e => profile.LargeEvents.Any(large =>
            e.SlotId == slots[large.Zone].Slot.SlotId && e.OccurredAt >= large.Start && e.OccurredAt < large.End));

        var hash = SimulationWriter.Sha256(SimulationWriter.ToNdjson(events));

        Assert.Equal(RecordedHashes.ProfiledSeed42, hash);
    }

    /// <summary>Per mille of the zone's reports that say "occupied" in one hour (3 000 slots in the zone).</summary>
    private static int OccupiedShare(DemandProfile profile, int zone, DateTimeOffset hour)
    {
        var slots = ProfiledSlots.Synthetic(seed: 42, count: 9000, zones: 3);
        var inZone = slots.Where(s => s.Zone == zone).Select(s => s.Slot.SlotId).ToHashSet();
        var reports = ProfiledHistory.Events(profile, slots, new ReportOptions(42, TimeSpan.FromSeconds(300)))
            .Where(e => e.OccurredAt >= hour && e.OccurredAt < hour.AddHours(1) && inZone.Contains(e.SlotId))
            .ToList();
        return reports.Count(e => e.Type == OccupancyStates.Occupied) * 1000 / reports.Count;
    }
}
