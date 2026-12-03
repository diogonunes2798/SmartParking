using Parking.Simulator.Cli;

namespace Parking.UnitTests.Simulator;

public sealed class ProfileCommandTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("parking-profile-");

    [Fact]
    public async Task Profile_SameSeedTwice_WritesIdenticalFilesAndPrintsTheSameHashes()
    {
        var (firstExit, firstOutput) = await RunAsync("a");
        var (secondExit, secondOutput) = await RunAsync("b");

        Assert.Equal(ExitCodes.Success, firstExit);
        Assert.Equal(ExitCodes.Success, secondExit);
        Assert.Equal(firstOutput, secondOutput);
        Assert.Equal(await ReadAsync("a.json"), await ReadAsync("b.json"));
        Assert.Equal(await ReadAsync("a.ndjson"), await ReadAsync("b.ndjson"));
    }

    [Fact]
    public async Task Profile_ExistingOutput_ReturnsValidationFailed()
    {
        await File.WriteAllTextAsync(Path("a.json"), "{}", TestContext.Current.CancellationToken);

        var (exit, _) = await RunAsync("a");

        Assert.Equal(ExitCodes.ValidationFailed, exit);
    }

    public void Dispose() => directory.Delete(recursive: true);

    private async Task<(int Exit, string Output)> RunAsync(string name)
    {
        using var output = new StringWriter();
        var exit = await SimulatorCommand.Create()
            .Parse(["profile", "--seed", "42", "--start", "2027-01-04T00:00:00Z", "--days", "2", "--zones", "3",
                "--slots", "4", "--report-seconds", "3000", "--out", Path($"{name}.json"), "--events-out", Path($"{name}.ndjson")])
            .InvokeAsync(new() { Output = output, Error = TextWriter.Null }, TestContext.Current.CancellationToken);
        return (exit, output.ToString());
    }

    private Task<byte[]> ReadAsync(string name) => File.ReadAllBytesAsync(Path(name), TestContext.Current.CancellationToken);

    private string Path(string name) => System.IO.Path.Combine(directory.FullName, name);
}
