using Parking.LoadTests;

namespace Parking.UnitTests.Load;

public sealed class ScenarioDefinitionTests
{
    [Fact]
    public void Find_RampStep_TakesTheRateItIsGivenWithTheMixOfE2()
    {
        var step = ScenarioDefinition.Find("F1-RAMP", 255m)!;

        Assert.Equal(255m, step.EventsPerSecond);
        Assert.Equal(TimeSpan.FromMinutes(3), step.Duration);
        Assert.Equal(TimeSpan.FromMinutes(3), step.WarmUp);
        Assert.Equal(25.5m, step.AvailabilityRate);
        Assert.Equal(2.55m, step.SessionOpenRate);
    }

    [Fact]
    public void Find_RampStepWithoutRate_FindsNothing() => Assert.Null(ScenarioDefinition.Find("F1-RAMP"));

    [Theory]
    [InlineData("E1")]
    [InlineData("E2")]
    [InlineData("E3")]
    [InlineData("J1")]
    public void Find_EveryScenario_WarmsUpForNoLongerThanItRuns(string id)
    {
        var scenario = ScenarioDefinition.Find(id)!;

        Assert.True(scenario.WarmUp <= scenario.Duration);
    }

    [Fact]
    public void Find_RampStep_WarmsUpForNoLongerThanItRuns()
    {
        var step = ScenarioDefinition.Find("F1-RAMP", 340m)!;

        Assert.True(step.WarmUp <= step.Duration);
    }

    [Fact]
    public void Find_J1_IsTheNominalLoadForADayWithReadsAndNoSessionOpens()
    {
        var day = ScenarioDefinition.Find("J1")!;

        Assert.Equal(17m, day.EventsPerSecond);
        Assert.Equal(TimeSpan.FromHours(24), day.Duration);
        Assert.Equal(TimeSpan.FromMinutes(5), day.WarmUp);
        Assert.Equal(1.7m, day.AvailabilityRate);
        Assert.Equal(0m, day.SessionOpenRate);
    }

    [Theory]
    [InlineData("E1", 8.5)]
    [InlineData("E2", 17)]
    [InlineData("E3", 170)]
    public void Find_ScenarioOfTheSpecification_KeepsItsRate(string id, double rate)
    {
        var scenario = ScenarioDefinition.Find(id)!;

        Assert.Equal((decimal)rate, scenario.EventsPerSecond);
    }
}
