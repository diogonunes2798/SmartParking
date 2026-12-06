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
    public void Inject_RateThatNeedsMoreThanTenSeconds_Refuses() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => EventScenario.Inject(0.07m));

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
