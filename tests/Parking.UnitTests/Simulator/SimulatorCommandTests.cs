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

    [Fact]
    public async Task Send_NoNewSensor_IsNotRejectedByTheOptionRules()
    {
        using var error = new StringWriter();
        var existing = WriteSlots();
        var previous = Environment.GetEnvironmentVariable(SendCommand.SigningKeyVariable);
        Environment.SetEnvironmentVariable(SendCommand.SigningKeyVariable, "not-a-real-key-only-for-the-option-rules");
        try
        {
            // --out exists, so the command stops there, before it connects to anything.
            await RunAsync(error, "send", "--base-url", "https://localhost:1", "--new-sensors", "0", "--duration-seconds", "10",
                "--change-after-seconds", "60", "--out", existing, "--commit", "x");
        }
        finally
        {
            Environment.SetEnvironmentVariable(SendCommand.SigningKeyVariable, previous);
        }

        Assert.Contains("--out must not exist", error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Seed_WindowEndingInTheFuture_ReturnsValidationFailed()
    {
        using var error = new StringWriter();

        var exit = await RunAsync(error, "seed", "--base-url", "https://localhost:1", "--seed", "1", "--start", "2999-01-01T00:00:00Z",
            "--out", Path("seed.json"), "--commit", "x");

        Assert.Equal(ExitCodes.ValidationFailed, exit);
        Assert.Contains("future", error.ToString(), StringComparison.Ordinal);
        Assert.False(File.Exists(Path("seed.json")));
    }

    public void Dispose() => directory.Delete(recursive: true);

    private static Task<int> RunAsync(TextWriter error, params string[] args) =>
        SimulatorCommand.Create().Parse(args).InvokeAsync(new() { Output = TextWriter.Null, Error = error }, TestContext.Current.CancellationToken);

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
