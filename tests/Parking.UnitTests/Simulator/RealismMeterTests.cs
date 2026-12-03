using Parking.Simulator.Profiles;
using Parking.Simulator.Realism;

namespace Parking.UnitTests.Simulator;

public sealed class RealismMeterTests
{
    private static readonly DateTimeOffset Start = new(2027, 1, 4, 0, 0, 0, TimeSpan.Zero);

    private static readonly Guid A = Guid.Parse("0193a000-0000-7000-8000-00000000000a");

    private static readonly Guid B = Guid.Parse("0193a000-0000-7000-8000-00000000000b");

    [Fact]
    public void OccupationMeter_CountsFreeToOccupiedAndTimesTheCompletedOnes()
    {
        var meter = new OccupationMeter();

        // A starts occupied (not counted: its beginning is unknown), is freed, occupied 20 min, then
        // occupied again and still so at the end. B stays free.
        meter.Add(A, occupied: true, Start);
        meter.Add(A, occupied: false, Start.AddMinutes(5));
        meter.Add(A, occupied: true, Start.AddMinutes(10));
        meter.Add(A, occupied: true, Start.AddMinutes(20));
        meter.Add(A, occupied: false, Start.AddMinutes(30));
        meter.Add(A, occupied: true, Start.AddMinutes(40));
        meter.Add(B, occupied: false, Start);
        meter.Add(B, occupied: false, Start.AddMinutes(30));

        Assert.Equal(2, meter.Occupations);
        Assert.Equal(TimeSpan.FromMinutes(20), meter.MeanDuration);
    }

    [Fact]
    public void ReleaseMeter_CountsTheSlotsOccupiedBeforeTheEndAndFreeJustAfter()
    {
        var end = Start.AddHours(21);
        var large = new LargeEvent(0, Start.AddHours(18), end, 950);
        var meter = new ReleaseMeter([large], new Dictionary<Guid, int> { [A] = 0, [B] = 0 }, TimeSpan.FromMinutes(5));

        meter.Add(A, occupied: true, end.AddMinutes(-2));
        meter.Add(A, occupied: false, end.AddMinutes(3));
        // Freed, but only after the interval that follows the end.
        meter.Add(B, occupied: true, end.AddMinutes(-2));
        meter.Add(B, occupied: false, end.AddMinutes(8));

        Assert.Equal(1, Assert.Single(meter.Freed).Value);
    }

    [Fact]
    public void CurveFit_KnownSeries_GivesCorrelationAndMeanAbsoluteDeviation()
    {
        var (correlation, deviation) = CurveFit.Compare([100, 200, 300], [110, 210, 340]);

        Assert.InRange(correlation, 0.98, 1.0);
        Assert.Equal(20, deviation, precision: 6);
    }
}
