using System.CommandLine;
using System.Globalization;
using System.Text.Json;
using Parking.Simulator.Generation;

namespace Parking.Simulator.Cli;

/// <summary>
/// <c>generate</c>: reads the slots file, writes the deliveries (NDJSON) and the expected state
/// (JSON), and prints the SHA-256 of the deliveries to stdout, to be recorded with the seed.
/// </summary>
internal static class SimulatorCommand
{
    private static readonly JsonSerializerOptions SlotFileJson = new(JsonSerializerDefaults.Web);

    public static RootCommand Create()
    {
        Option<int> seed = new("--seed") { Description = "Generator seed (record it with the run)", Required = true };
        Option<FileInfo> slots = new("--slots") { Description = "JSON array of { slotId, sensorId }", Required = true };
        slots.AcceptExistingOnly();
        var start = InstantOption("--start", "Instant before the first event, ISO 8601 (e.g. 2027-01-04T00:00:00Z)");
        start.DefaultValueFactory = _ => new DateTimeOffset(2027, 1, 4, 0, 0, 0, TimeSpan.Zero);
        Option<int> eventsPerSlot = new("--events-per-slot") { Description = "Events per slot", DefaultValueFactory = _ => 20 };
        eventsPerSlot.Validators.Add(result =>
        {
            if (result.GetValue(eventsPerSlot) < 0)
            {
                result.AddError("--events-per-slot must not be negative.");
            }
        });
        Option<int> meanDwellSeconds = new("--mean-dwell-seconds") { Description = "Mean time between a slot's events", DefaultValueFactory = _ => 1800 };
        meanDwellSeconds.Validators.Add(result =>
        {
            if (result.GetValue(meanDwellSeconds) < 1)
            {
                result.AddError("--mean-dwell-seconds must be at least 1.");
            }
        });
        var duplicateRate = Rate("--duplicate-rate", "Share of events delivered twice (A2, G3)");
        var reorderRate = Rate("--reorder-rate", "Share of events delivered late (A3)");
        var repeatRate = Rate("--repeat-rate", "Share of events repeating the previous state");
        Option<int> reorderWindowSeconds = new("--reorder-window-seconds") { Description = "Largest delivery delay", DefaultValueFactory = _ => 300 };
        reorderWindowSeconds.Validators.Add(result =>
        {
            if (result.GetValue(reorderWindowSeconds) < 0)
            {
                result.AddError("--reorder-window-seconds must not be negative.");
            }
        });
        Option<FileInfo> output = new("--out") { Description = "Deliveries, NDJSON in send order", Required = true };
        Option<FileInfo> expected = new("--expected") { Description = "Expected final state per slot, JSON", Required = true };

        Command generate = new("generate", "Generate occupancy events and the state they must produce")
        {
            seed, slots, start, eventsPerSlot, meanDwellSeconds, duplicateRate, reorderRate, reorderWindowSeconds, repeatRate, output, expected,
        };
        generate.SetAction((parseResult, cancellationToken) =>
        {
            var options = new SimulationOptions(
                parseResult.GetValue(seed),
                parseResult.GetValue(start),
                parseResult.GetValue(eventsPerSlot),
                TimeSpan.FromSeconds(parseResult.GetValue(meanDwellSeconds)),
                parseResult.GetValue(duplicateRate),
                parseResult.GetValue(reorderRate),
                TimeSpan.FromSeconds(parseResult.GetValue(reorderWindowSeconds)),
                parseResult.GetValue(repeatRate));
            return GenerateAsync(parseResult, parseResult.GetValue(slots)!, options, parseResult.GetValue(output)!, parseResult.GetValue(expected)!, cancellationToken);
        });

        return new RootCommand("Deterministic occupancy event simulator (spec section 4, guião F3 step 3)") { generate, SendCommand.Create(), SeedCommand.Create(), ProfileCommand.Create(), LoadPlanCommand.Create(), RealismCommand.Create() };
    }

    /// <summary>An ISO 8601 instant, read as UTC when it has no offset.</summary>
    internal static Option<DateTimeOffset> InstantOption(string name, string description) => new(name)
    {
        Description = description,
        CustomParser = result =>
        {
            if (result.Tokens is [var token]
                && DateTimeOffset.TryParse(token.Value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var instant))
            {
                return instant.ToUniversalTime();
            }

            result.AddError($"{name} must be an ISO 8601 instant, e.g. 2027-01-04T00:00:00Z.");
            return default;
        },
    };

    private static async Task<int> GenerateAsync(
        ParseResult parseResult, FileInfo slotsFile, SimulationOptions options, FileInfo output, FileInfo expected, CancellationToken cancellationToken)
    {
        var stdout = parseResult.InvocationConfiguration.Output;
        var stderr = parseResult.InvocationConfiguration.Error;
        try
        {
            var slots = await ReadSlotsAsync(slotsFile, cancellationToken);
            if (slots is null)
            {
                await stderr.WriteLineAsync($"{slotsFile.FullName}: expected a JSON array of {{ slotId, sensorId }} with distinct, non-empty ids.");
                return ExitCodes.ValidationFailed;
            }

            var result = OccupancySimulation.Generate(slots, options);
            var deliveries = SimulationWriter.ToNdjson(result.Deliveries);
            await File.WriteAllTextAsync(output.FullName, deliveries, cancellationToken);
            await File.WriteAllTextAsync(expected.FullName, SimulationWriter.ToJson(result.Expected), cancellationToken);

            await stdout.WriteLineAsync(SimulationWriter.Sha256(deliveries));
            return ExitCodes.Success;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await stderr.WriteLineAsync("Cancelled.");
            return ExitCodes.Cancelled;
        }
    }

    private static async Task<List<SimulatedSlot>?> ReadSlotsAsync(FileInfo file, CancellationToken cancellationToken)
    {
        List<SlotFileEntry>? entries;
        try
        {
            await using var stream = file.OpenRead();
            entries = await JsonSerializer.DeserializeAsync<List<SlotFileEntry>>(stream, SlotFileJson, cancellationToken);
        }
        catch (JsonException)
        {
            return null;
        }

        var valid = entries is not null
            && entries.TrueForAll(e => e.SlotId != Guid.Empty && e.SensorId != Guid.Empty)
            && entries.DistinctBy(e => e.SlotId).Count() == entries.Count;
        return valid ? [.. entries!.Select(e => new SimulatedSlot(e.SlotId, e.SensorId))] : null;
    }

    private static Option<double> Rate(string name, string description)
    {
        // Invariant culture: the default parser follows the machine's culture (pt-PT reads "0.25"
        // as invalid), and the same command line must give the same events on every machine.
        return new Option<double>(name)
        {
            Description = $"{description}, 0 to 1 (e.g. 0.25)",
            DefaultValueFactory = _ => 0,
            CustomParser = result =>
            {
                if (result.Tokens is [var token]
                    && double.TryParse(token.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var rate)
                    && rate is >= 0 and <= 1)
                {
                    return rate;
                }

                result.AddError($"{name} must be a number between 0 and 1, with '.' as the decimal separator.");
                return 0;
            },
        };
    }
}
