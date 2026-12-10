using Parking.LoadTests;

namespace Parking.UnitTests.Load;

public sealed class ScenarioDefinitionTests
{
    [Fact]
    public void Find_RampStep_TakesTheRateItIsGivenWithTheMixOfE2()
    {
        var step = ScenarioDefinition.Find("F1-RAMP", 255m)!;

        Assert.Equal(255m, step.EventsPerSecond);
        Assert.Equal(TimeSpan.FromMinutes(2), step.Duration);
        Assert.Equal(TimeSpan.FromSeconds(30), step.WarmUp);
        Assert.Equal(25.5m, step.AvailabilityRate);
        Assert.Equal(2.55m, step.SessionOpenRate);
    }

    [Fact]
    public void Find_RampStepWithoutRate_FindsNothing() => Assert.Null(ScenarioDefinition.Find("F1-RAMP"));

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
