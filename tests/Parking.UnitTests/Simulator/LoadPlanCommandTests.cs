using System.Text.Json;
using Parking.Simulator.Cli;

namespace Parking.UnitTests.Simulator;

public sealed class LoadPlanCommandTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("parking-load-plan-");

    [Fact]
    public async Task LoadPlan_SameSeedTwice_WritesIdenticalFilesWhoseCountsMatchTheSummary()
    {
        var (firstExit, firstOutput) = await RunAsync("a.ndjson");
        var (secondExit, secondOutput) = await RunAsync("b.ndjson");

        Assert.Equal((ExitCodes.Success, ExitCodes.Success), (firstExit, secondExit));
        Assert.Equal(firstOutput, secondOutput);
        var lines = await File.ReadAllLinesAsync(Path("a.ndjson"), TestContext.Current.CancellationToken);
        Assert.Equal(lines, await File.ReadAllLinesAsync(Path("b.ndjson"), TestContext.Current.CancellationToken));
        var kinds = lines.Select(line => JsonDocument.Parse(line).RootElement.GetProperty("kind").GetString()!).CountBy(kind => kind).ToDictionary();
        using var summary = JsonDocument.Parse(firstOutput);
        var root = summary.RootElement;
        Assert.Equal(root.GetProperty("duplicates").GetInt32(), kinds["Duplicate"]);
        Assert.Equal(root.GetProperty("late").GetInt32(), kinds["Late"]);
        Assert.Equal(root.GetProperty("invalid").GetInt32(), kinds["Invalid"]);
        Assert.Equal(root.GetProperty("events").GetInt32(), kinds["Valid"] + kinds["Late"]);
        Assert.True(root.GetProperty("newSensorEvents").GetInt32() > 0);
    }

    public void Dispose() => directory.Delete(recursive: true);

    private async Task<(int Exit, string Output)> RunAsync(string name)
    {
        using var output = new StringWriter();
        var exit = await SimulatorCommand.Create()
            .Parse(["load-plan", "--seed", "42", "--slots", "100", "--zones", "3", "--events-per-second", "3.5",
                "--skewed-sensors", "2", "--silent-sensors", "1",
                "--duration-seconds", "600", "--new-sensor-after-seconds", "300", "--out", Path(name)])
            .InvokeAsync(new() { Output = output, Error = TextWriter.Null }, TestContext.Current.CancellationToken);
        return (exit, output.ToString());
    }

    private string Path(string name) => System.IO.Path.Combine(directory.FullName, name);
}
