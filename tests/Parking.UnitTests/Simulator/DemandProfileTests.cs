using Parking.Simulator.Generation;
using Parking.Simulator.Profiles;

namespace Parking.UnitTests.Simulator;

public sealed class DemandProfileTests
{
    /// <summary>A Monday.</summary>
    private static readonly DateTimeOffset Start = new(2027, 1, 4, 0, 0, 0, TimeSpan.Zero);

    private static DemandProfile Profile(int seed = 42, int days = 28, int zones = 6) =>
        DemandProfiles.Generate(new ProfileOptions(seed, Start, days, zones));

    [Fact]
    public void Generate_SameSeed_ProducesIdenticalProfile()
    {
        Assert.Equal(DemandProfileWriter.ToJson(Profile()), DemandProfileWriter.ToJson(Profile()));
    }

    [Fact]
    public void Generate_Seed42_MatchesRecordedHash()
    {
        var hash = SimulationWriter.Sha256(DemandProfileWriter.ToJson(Profile()));

        Assert.Equal(RecordedHashes.DemandProfileSeed42, hash);
    }

    [Fact]
    public void Generate_DifferentSeeds_ProduceDifferentProfiles()
    {
        Assert.NotEqual(DemandProfileWriter.ToJson(Profile(seed: 42)), DemandProfileWriter.ToJson(Profile(seed: 43)));
    }

    [Fact]
    public void Generate_EveryZone_HasThreeDayCurvesWithinRange()
    {
        var profile = Profile();

        Assert.Equal(6, profile.Zones.Count);
        Assert.All(profile.Zones, zone => Assert.All(
            new[] { zone.Weekday, zone.Saturday, zone.Sunday },
            curve =>
            {
                Assert.Equal(24, curve.Count);
                Assert.All(curve, value => Assert.InRange(value, 0, 1000));
            }));
    }

    [Fact]
    public void Generate_ThreeZonesOrMore_HasEveryKind()
    {
        var kinds = Profile(zones: 3).Zones.Select(zone => zone.Kind).Order();

        Assert.Equal(Enum.GetValues<ZoneKind>(), kinds);
    }

    [Fact]
    public void Generate_CommercialZone_IsBusierOnAWeekdayThanOnASunday()
    {
        var commercial = Profile().Zones.First(zone => zone.Kind == ZoneKind.Commercial);

        Assert.True(commercial.Weekday[11] > commercial.Sunday[11] + 300);
    }

    [Fact]
    public void Generate_LargeEvents_AreInLeisureZonesInsideTheWindow()
    {
        var profile = Profile(days: 120);

        Assert.NotEmpty(profile.LargeEvents);
        Assert.All(profile.LargeEvents, large =>
        {
            Assert.Equal(ZoneKind.Leisure, profile.Zones[large.Zone].Kind);
            Assert.InRange(large.Start, Start, Start.AddDays(120));
            Assert.True(large.End > large.Start && large.End <= Start.AddDays(120));
        });
    }

    [Fact]
    public void OccupancyPerMille_DuringALargeEvent_IsThePeakAndOtherwiseTheCurve()
    {
        var profile = Profile(days: 120);
        var large = profile.LargeEvents[0];
        var zone = profile.Zones[large.Zone];

        var during = profile.OccupancyPerMille(large.Zone, large.Start);
        var weekBefore = large.Start.AddHours(-12);
        var outside = profile.OccupancyPerMille(large.Zone, weekBefore);

        Assert.Equal(large.OccupancyPerMille, during);
        Assert.Equal(zone.Curve(weekBefore.DayOfWeek)[weekBefore.Hour], outside);
    }
}
