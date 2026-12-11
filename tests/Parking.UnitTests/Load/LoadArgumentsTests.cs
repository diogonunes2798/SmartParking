using Parking.LoadTests;

namespace Parking.UnitTests.Load;

public sealed class LoadArgumentsTests
{
    private static readonly string[] Required =
    [
        "--scenario", "E1", "--base-url", "https://localhost:8443", "--clock-offset", "-11:24:29", "--seed", "20261204",
        "--commit", "abc", "--out", "nothing-here-yet.json",
    ];

    [Fact]
    public void TryParse_RequiredArguments_ReadsThem()
    {
        var ok = LoadArguments.TryParse(Required, out var options, out _);

        Assert.True(ok);
        Assert.Equal("E1", options!.Scenario);
        Assert.Equal(-new TimeSpan(11, 24, 29), options.ClockOffset);
        Assert.Equal(20261204, options.Seed);
        Assert.False(options.Uncommitted);
        Assert.Null(options.Duration);
    }

    [Theory]
    [InlineData(null, "formative")]
    [InlineData("summative", "summative")]
    public void TryParse_Kind_IsFormativeUnlessTold(string? told, string expected)
    {
        string[] args = told is null ? [.. Required] : [.. Required, "--kind", told];

        var ok = LoadArguments.TryParse(args, out var options, out _);

        Assert.True(ok);
        Assert.Equal(expected, options!.Kind);
    }

    [Fact]
    public void TryParse_UnknownKind_Refuses() => Assert.False(LoadArguments.TryParse([.. Required, "--kind", "official"], out _, out _));

    [Fact]
    public void TryParse_OptionalArguments_ReadsThem()
    {
        string[] args = [.. Required, "--uncommitted", "--duration-seconds", "60", "--warm-up-seconds", "10", "--start", "2026-12-06T06:00:00Z"];

        var ok = LoadArguments.TryParse(args, out var options, out _);

        Assert.True(ok);
        Assert.True(options!.Uncommitted);
        Assert.Equal(TimeSpan.FromSeconds(60), options.Duration);
        Assert.Equal(TimeSpan.FromSeconds(10), options.WarmUp);
        Assert.Equal(new DateTimeOffset(2026, 12, 6, 6, 0, 0, TimeSpan.Zero), options.Start);
    }

    [Theory]
    [InlineData("--seed")]
    [InlineData("--clock-offset")]
    public void TryParse_MissingRequired_Refuses(string name)
    {
        var args = Required.Where((_, i) => i < Array.IndexOf(Required, name) || i > Array.IndexOf(Required, name) + 1).ToArray();

        var ok = LoadArguments.TryParse(args, out var options, out var error);

        Assert.False(ok);
        Assert.Null(options);
        Assert.Contains(name, error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("--nonsense", "1")]
    [InlineData("--duration-seconds", "0")]
    [InlineData("--clock-offset", "eleven")]
    public void TryParse_BadArgument_Refuses(string name, string value)
    {
        string[] args = name == "--clock-offset"
            ? [.. Required.Select(a => a == "-11:24:29" ? value : a)]
            : [.. Required, name, value];

        var ok = LoadArguments.TryParse(args, out _, out _);

        Assert.False(ok);
    }

    [Fact]
    public void TryParse_SeedOfTheDatasets_RefusesBecauseTheEventIdsWouldRepeatTheHistorys()
    {
        string[] args = [.. Required.Select(a => a == "20261204" ? "20261203" : a)];

        var ok = LoadArguments.TryParse(args, out _, out var error);

        Assert.False(ok);
        Assert.Contains("duplicates", error, StringComparison.Ordinal);
    }

    [Fact]
    public void TryParse_OutputThatExists_Refuses()
    {
        var existing = Path.GetTempFileName();
        try
        {
            string[] args = [.. Required.Select(a => a == "nothing-here-yet.json" ? existing : a)];

            var ok = LoadArguments.TryParse(args, out _, out var error);

            Assert.False(ok);
            Assert.Contains("--out", error, StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(existing);
        }
    }

    [Fact]
    public void TryParse_RampWithItsRate_ReadsIt()
    {
        string[] args = [.. Required.Select(a => a == "E1" ? "F1-RAMP" : a), "--rate", "255"];

        var ok = LoadArguments.TryParse(args, out var options, out _);

        Assert.True(ok);
        Assert.Equal(255m, options!.Rate);
    }

    [Theory]
    [InlineData("F1-RAMP", null)]
    [InlineData("F1-RAMP", "0")]
    [InlineData("F1-RAMP", "fast")]
    // The rates of the specification's scenarios are not for the command line to change.
    [InlineData("E2", "255")]
    public void TryParse_RateThatDoesNotFitTheScenario_Refuses(string scenario, string? rate)
    {
        string[] args = [.. Required.Select(a => a == "E1" ? scenario : a), .. rate is null ? Array.Empty<string>() : ["--rate", rate]];

        var ok = LoadArguments.TryParse(args, out _, out var error);

        Assert.False(ok);
        Assert.Contains("--rate", error, StringComparison.Ordinal);
    }
}
