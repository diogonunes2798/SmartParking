using Parking.Simulator.Anomalies;
using Parking.Simulator.Generation;
using Parking.Simulator.Profiles;

namespace Parking.UnitTests.Simulator;

/// <summary>Desynchronised clocks and silent sensors (report section 7.1.3; F5-6A).</summary>
public sealed class SensorFaultsTests
{
    private static readonly DateTimeOffset Start = new(2027, 1, 4, 0, 0, 0, TimeSpan.Zero);

    private static readonly List<SimulatedEvent> Events =
    [
        .. ProfiledHistory.Events(
            DemandProfiles.Generate(new ProfileOptions(42, Start, 1, 3)),
            ProfiledSlots.Synthetic(seed: 42, count: 50, zones: 3),
            new ReportOptions(42, TimeSpan.FromSeconds(60), Duration: TimeSpan.FromMinutes(30))),
    ];

    [Fact]
    public void Apply_NoFaultAsked_LeavesTheEventsAsTheyAre()
    {
        Assert.Equal(Events, SensorFaults.Apply(Events, new SensorFaultOptions(Seed: 1)));
    }

    [Fact]
    public void Apply_SkewedSensors_ShiftOnlyTheirInstantsByAConstantAndKeepTheSendOrder()
    {
        var options = new SensorFaultOptions(Seed: 1, SkewedSensors: 5, MaxSkew: TimeSpan.FromSeconds(120));

        var skewed = SensorFaults.Apply(Events, options);

        Assert.Equal(Events.Select(e => e.EventId), skewed.Select(e => e.EventId));
        var offsets = Events.Zip(skewed, (was, now) => (was.SensorId, Offset: now.OccurredAt - was.OccurredAt))
            .GroupBy(x => x.SensorId)
            .Select(g => g.Select(x => x.Offset).Distinct().Single())
            .ToList();
        Assert.Equal(5, offsets.Count(offset => offset != TimeSpan.Zero));
        Assert.All(offsets, offset => Assert.True(offset.Duration() <= TimeSpan.FromSeconds(120)));
        Assert.Equal(skewed, SensorFaults.Apply(Events, options));
    }

    [Fact]
    public void Apply_SilentSensors_SendNothingInTheWindow()
    {
        var options = new SensorFaultOptions(
            Seed: 1, SilentSensors: 3, SilentFrom: Start.AddMinutes(10), SilentFor: TimeSpan.FromMinutes(10));

        var kept = SensorFaults.Apply(Events, options);

        var removed = Events.Except(kept).ToList();
        Assert.Equal(3, removed.Select(e => e.SensorId).Distinct().Count());
        Assert.All(removed, e => Assert.InRange(e.OccurredAt, Start.AddMinutes(10), Start.AddMinutes(20)));
        var silent = removed.Select(e => e.SensorId).ToHashSet();
        Assert.DoesNotContain(kept, e => silent.Contains(e.SensorId) && e.OccurredAt >= Start.AddMinutes(10) && e.OccurredAt < Start.AddMinutes(20));
        // A minute between reports: 10 are missing from each silent sensor.
        Assert.InRange(removed.Count, 27, 33);
    }

    [Fact]
    public void Apply_MoreSensorsThanThereAre_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => SensorFaults.Apply(Events, new SensorFaultOptions(Seed: 1, SkewedSensors: 51)));
    }
}
