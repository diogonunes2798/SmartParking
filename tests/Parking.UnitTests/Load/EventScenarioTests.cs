using Parking.LoadTests;

namespace Parking.UnitTests.Load;

public sealed class EventScenarioTests
{
    [Theory]
    [InlineData(17, 17, 1)]
    [InlineData(170, 170, 1)]
    [InlineData(8.5, 17, 2)]
    [InlineData(0.3, 3, 10)]
    public void Inject_Rate_IsWholeNumberOverWholeSeconds(double perSecond, int rate, int seconds)
    {
        var (count, interval) = EventScenario.Inject((decimal)perSecond);

        Assert.Equal(rate, count);
        Assert.Equal(TimeSpan.FromSeconds(seconds), interval);
    }

    [Fact]
    public void Inject_RateWithNoWholeCountInTenSeconds_IsOneRequestEveryInterval()
    {
        var (count, interval) = EventScenario.Inject(0.17m);

        Assert.Equal(1, count);
        Assert.Equal(1 / 0.17, interval.TotalSeconds, 6);
    }

    [Fact]
    public void Inject_WithDuplicatesAndInvalidOnTop_SendsThemInTheSameTimeAsTheEvents()
    {
        // 17 events a second and 1.5 % on top: 17 deliveries every 17 / 17.255 s (F5-RATE).
        var (count, interval) = EventScenario.Inject(17m, deliveriesPerEvent: 1.015);

        Assert.Equal(17, count);
        Assert.Equal(17 / (17 * 1.015), interval.TotalSeconds, 6);
    }

    [Fact]
    public void Inject_RateOfZero_Refuses() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => EventScenario.Inject(0m));

    [Theory]
    [InlineData("E2", 17, 1.7, 0.17, 60)]
    [InlineData("E3", 170, 17, 1.7, 15)]
    public void Find_MixedScenario_HasTenReadsAndOneOpenPerHundredEvents(string id, double events, double reads, double opens, int minutes)
    {
        var scenario = ScenarioDefinition.Find(id)!;

        Assert.Equal((decimal)events, scenario.EventsPerSecond);
        Assert.Equal((decimal)reads, scenario.AvailabilityRate);
        Assert.Equal((decimal)opens, scenario.SessionOpenRate);
        Assert.Equal(TimeSpan.FromMinutes(minutes), scenario.Duration);
        Assert.Equal(TimeSpan.FromMinutes(5), scenario.WarmUp);
    }

    [Fact]
    public void Find_F1Backlog_IsSensorEventsOnlyWithoutWarmUp()
    {
        var backlog = ScenarioDefinition.Find("F1-BACKLOG")!;

        Assert.Equal(300m, backlog.EventsPerSecond);
        Assert.Equal(TimeSpan.Zero, backlog.WarmUp);
        Assert.Equal(0m, backlog.AvailabilityRate + backlog.SessionOpenRate);
    }

    [Fact]
    public void Find_E1_HasNoMix()
    {
        var e1 = ScenarioDefinition.Find("E1")!;

        Assert.Equal(0m, e1.AvailabilityRate);
        Assert.Equal(0m, e1.SessionOpenRate);
    }

    [Fact]
    public void Find_E1_IsHalfTheNominalLoadForHalfAnHour()
    {
        var e1 = ScenarioDefinition.Find("E1");

        Assert.Equal(8.5m, e1!.EventsPerSecond);
        Assert.Equal(TimeSpan.FromMinutes(30), e1.Duration);
        Assert.Equal(TimeSpan.FromMinutes(5), e1.WarmUp);
    }

    [Fact]
    public void Find_UnknownScenario_ReturnsNull() => Assert.Null(ScenarioDefinition.Find("Z9"));
}
