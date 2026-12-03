using System.CommandLine;
using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Parking.Seeder;

/// <summary>
/// <c>catalogue</c> creates parks, slots, sensors, tariffs, drivers and open sessions; <c>history</c>
/// loads the events of that catalogue (guião F5, step 7). Exit codes: 0 done, 1 refused or failed.
/// </summary>
internal static class SeederCommand
{
    private const int ProgressStep = 100_000;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public static RootCommand Create(IConfiguration configuration) =>
        new("Seeds the parking prototype for snapshots.") { Catalogue(configuration), History(configuration) };

    private static Command Catalogue(IConfiguration configuration)
    {
        var defaults = new CatalogueOptions(0);
        var seed = new Option<int>("--seed") { Required = true };
        var zones = Number("--zones", defaults.Zones);
        var parks = Number("--parks-per-zone", defaults.ParksPerZone);
        var slots = Number("--slots-per-park", defaults.SlotsPerPark);
        var drivers = Number("--drivers", defaults.Drivers);
        var sessions = Number("--open-sessions", defaults.OpenSessions);
        var output = new Option<FileInfo>("--out") { Required = true, Description = "The catalogue manifest; must not exist." };
        var command = new Command("catalogue", "Creates the catalogue, the drivers and the open sessions.")
        {
            seed, zones, parks, slots, drivers, sessions, output,
        };
        command.SetAction((parsed, cancellationToken) => RunAsync(
            configuration,
            parsed,
            parsed.GetValue(output)!,
            (services, ct) => services.GetRequiredService<CatalogueSeeder>().SeedAsync(
                new CatalogueOptions(
                    parsed.GetValue(seed), parsed.GetValue(zones), parsed.GetValue(parks), parsed.GetValue(slots),
                    parsed.GetValue(drivers), parsed.GetValue(sessions)),
                ct),
            cancellationToken));
        return command;
    }

    private static Command History(IConfiguration configuration)
    {
        var seed = new Option<int>("--seed") { Required = true };
        var catalogue = new Option<FileInfo>("--catalogue") { Required = true };
        var days = new Option<int>("--days") { Required = true };
        var interval = new Option<double>("--report-seconds") { Required = true, Description = "Seconds between a sensor's reports." };
        var end = new Option<string?>("--end") { Description = "UTC instant the history ends at; the clock's now by default." };
        var output = new Option<FileInfo>("--out") { Required = true, Description = "The history manifest; must not exist." };
        var command = new Command("history", "Loads the events of a catalogue into the event store.")
        {
            seed, catalogue, days, interval, end, output,
        };
        command.SetAction((parsed, cancellationToken) => RunAsync(
            configuration,
            parsed,
            parsed.GetValue(output)!,
            async (services, ct) =>
            {
                var manifest = JsonSerializer.Deserialize<CatalogueManifest>(
                    await File.ReadAllTextAsync(parsed.GetValue(catalogue)!.FullName, ct), Json)
                    ?? throw new SeedingRefusedException("The catalogue manifest is empty.");
                var clock = services.GetRequiredService<TimeProvider>();
                var until = parsed.GetValue(end) is { } text
                    ? DateTimeOffset.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal)
                    : DateTimeOffset.FromUnixTimeSeconds(clock.GetUtcNow().ToUnixTimeSeconds());
                var options = new HistoryOptions(
                    parsed.GetValue(seed), parsed.GetValue(days), TimeSpan.FromSeconds(parsed.GetValue(interval)), until);
                var log = parsed.InvocationConfiguration.Output;
                var next = ProgressStep;
                return await services.GetRequiredService<HistoryLoader>().LoadAsync(
                    manifest,
                    options,
                    count =>
                    {
                        if (count >= next)
                        {
                            next += ProgressStep;
                            log.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{count} events loaded"));
                        }
                    },
                    ct);
            },
            cancellationToken));
        return command;
    }

    private static async Task<int> RunAsync<T>(
        IConfiguration configuration,
        ParseResult parsed,
        FileInfo output,
        Func<IServiceProvider, CancellationToken, Task<T>> work,
        CancellationToken cancellationToken)
    {
        var error = parsed.InvocationConfiguration.Error;
        if (output.Exists)
        {
            await error.WriteLineAsync($"{output.FullName} already exists.");
            return 1;
        }

        try
        {
            await using var provider = SeederComposition.Build(configuration);
            await using var scope = provider.CreateAsyncScope();
            var manifest = await work(scope.ServiceProvider, cancellationToken);
            await using var stream = new FileStream(output.FullName, FileMode.CreateNew);
            await JsonSerializer.SerializeAsync(stream, manifest, Json, cancellationToken);
            await parsed.InvocationConfiguration.Output.WriteLineAsync($"Written {output.FullName}.");
            return 0;
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            // Outermost boundary of the tool: a message and an exit code.
            await error.WriteLineAsync($"Seeding failed: {exception.GetType().Name}: {exception.Message}");
            return 1;
        }
    }

    private static Option<int> Number(string name, int value) => new(name) { DefaultValueFactory = _ => value };
}
