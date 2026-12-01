using System.Globalization;
using Parking.Simulator.Cli;

namespace Parking.UnitTests.Simulator;

public sealed class SimulatorCommandTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("parking-simulator-");

    [Fact]
    public async Task Generate_SameSeedTwice_WritesIdenticalFiles()
    {
        var slots = WriteSlots();

        var firstExit = await RunAsync("generate", "--seed", "42", "--slots", slots, "--out", Path("a.ndjson"), "--expected", Path("a.json"));
        var secondExit = await RunAsync("generate", "--seed", "42", "--slots", slots, "--out", Path("b.ndjson"), "--expected", Path("b.json"));

        Assert.Equal(ExitCodes.Success, firstExit);
        Assert.Equal(ExitCodes.Success, secondExit);
        Assert.Equal(await File.ReadAllBytesAsync(Path("a.ndjson"), TestContext.Current.CancellationToken), await File.ReadAllBytesAsync(Path("b.ndjson"), TestContext.Current.CancellationToken));
        Assert.Equal(await File.ReadAllBytesAsync(Path("a.json"), TestContext.Current.CancellationToken), await File.ReadAllBytesAsync(Path("b.json"), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Generate_MissingSlotsFile_ReturnsParseFailure()
    {
        var exit = await RunAsync("generate", "--seed", "42", "--slots", Path("missing.json"), "--out", Path("a.ndjson"), "--expected", Path("a.json"));

        Assert.Equal(ExitCodes.Failure, exit);
    }

    [Fact]
    public async Task Generate_InvalidSlotsFile_ReturnsValidationFailed()
    {
        var slots = Path("slots.json");
        await File.WriteAllTextAsync(slots, "[{\"slotId\":\"not-a-guid\"}]", TestContext.Current.CancellationToken);

        var exit = await RunAsync("generate", "--seed", "42", "--slots", slots, "--out", Path("a.ndjson"), "--expected", Path("a.json"));

        Assert.Equal(ExitCodes.ValidationFailed, exit);
    }

    [Fact]
    public async Task Generate_RateOutOfRange_ReturnsParseFailure()
    {
        var exit = await RunAsync("generate", "--seed", "42", "--slots", WriteSlots(), "--duplicate-rate", "1.5", "--out", Path("a.ndjson"), "--expected", Path("a.json"));

        Assert.Equal(ExitCodes.Failure, exit);
    }

    [Fact]
    public async Task Generate_InvariantRatesUnderPortugueseCulture_Succeeds()
    {
        var slots = WriteSlots();
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("pt-PT");
        int exit;
        try
        {
            exit = await RunAsync("generate", "--seed", "42", "--slots", slots, "--duplicate-rate", "0.25", "--start", "2027-01-04T00:00:00Z", "--out", Path("a.ndjson"), "--expected", Path("a.json"));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }

        Assert.Equal(ExitCodes.Success, exit);
    }

    public void Dispose() => directory.Delete(recursive: true);

    private string Path(string name) => System.IO.Path.Combine(directory.FullName, name);

    private string WriteSlots()
    {
        var path = Path("slots.json");
        File.WriteAllText(path, """
            [
              { "slotId": "0193a000-0000-7000-8000-000000000001", "sensorId": "0193a000-0000-7000-8000-0000000000a1" },
              { "slotId": "0193a000-0000-7000-8000-000000000002", "sensorId": "0193a000-0000-7000-8000-0000000000a2" }
            ]
            """);
        return path;
    }

    private static Task<int> RunAsync(params string[] args) =>
        SimulatorCommand.Create().Parse(args).InvokeAsync(new() { Output = TextWriter.Null, Error = TextWriter.Null }, TestContext.Current.CancellationToken);
}
