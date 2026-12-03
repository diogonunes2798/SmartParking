using System.CommandLine;
using System.Globalization;
using System.Text.Json;
using Parking.Simulator.Anomalies;
using Parking.Simulator.Generation;
using Parking.Simulator.Profiles;

namespace Parking.Simulator.Cli;

/// <summary>
/// <c>load-plan</c>: writes the deliveries of a run, anomalies included, as NDJSON in send order
/// (kind, invalid kind and request body), and prints their counts and SHA-256 as JSON. Slot ids are
/// synthetic; a run against a catalogue uses the same planner with its ids.
/// </summary>
internal static class LoadPlanCommand
{
    private static readonly DateTimeOffset Start = new(2027, 1, 4, 0, 0, 0, TimeSpan.Zero);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static Command Create()
    {
        Option<int> seed = new("--seed") { Description = "Generator seed (record it with the run)", Required = true };
        Option<int> slots = Number("--slots", "Slots", 5000, 2);
        Option<int> zones = Number("--zones", "Zones", 10, 1);
        Option<decimal> rate = new("--events-per-second")
        {
            Description = "Valid events a second; the reporting interval follows from it (e.g. 8.5)",
            DefaultValueFactory = _ => 17m,
            // Invariant culture: pt-PT would read "8.5" as invalid.
            CustomParser = result =>
            {
                if (result.Tokens is [var token]
                    && decimal.TryParse(token.Value, NumberStyles.Number, CultureInfo.InvariantCulture, out var value)
                    && value > 0)
                {
                    return value;
                }

                result.AddError("--events-per-second must be a positive number, with '.' as the decimal separator.");
                return 0;
            },
        };
        Option<int> durationSeconds = Number("--duration-seconds", "Length of the run, at most a day", 600, 1);
        Option<int> newSensors = Number("--new-sensors", "Sensors of a new type", 1, 0);
        Option<int> newAfter = Number("--new-sensor-after-seconds", "When they start reporting", 300, 0);
        Option<int> duplicates = Number("--duplicate-per-mille", "Duplicates per thousand events", 10, 0);
        Option<int> late = Number("--late-per-mille", "Out of order per thousand events", 5, 0);
        Option<int> invalid = Number("--invalid-per-mille", "Invalid messages per thousand events", 5, 0);
        Option<int> skewed = Number("--skewed-sensors", "Sensors with a wrong clock", 0, 0);
        Option<int> maxSkew = Number("--max-skew-seconds", "Largest clock error, at most 240", 120, 0);
        Option<int> silent = Number("--silent-sensors", "Sensors that go silent", 0, 0);
        Option<int> silentAfter = Number("--silent-after-seconds", "When they go silent", 300, 0);
        Option<int> silentFor = Number("--silent-seconds", "For how long", 300, 0);
        Option<FileInfo> output = new("--out") { Description = "Deliveries, NDJSON; must not exist", Required = true };

        Command command = new("load-plan", "Generate the deliveries of a run, with duplicates, late events, invalid messages and a new sensor")
        {
            seed, slots, zones, rate, durationSeconds, newSensors, newAfter, duplicates, late, invalid,
            skewed, maxSkew, silent, silentAfter, silentFor, output,
        };
        command.SetAction(async (parseResult, cancellationToken) =>
        {
            var stdout = parseResult.InvocationConfiguration.Output;
            var stderr = parseResult.InvocationConfiguration.Error;
            var file = parseResult.GetValue(output)!;
            var duration = TimeSpan.FromSeconds(parseResult.GetValue(durationSeconds));
            if (file.Exists || duration > TimeSpan.FromDays(1) || parseResult.GetValue(maxSkew) > 240)
            {
                await stderr.WriteLineAsync("--out must not exist, --duration-seconds must be at most a day and --max-skew-seconds at most 240.");
                return ExitCodes.ValidationFailed;
            }

            var run = parseResult.GetValue(seed);
            var profile = DemandProfiles.Generate(new ProfileOptions(run, Start, 1, parseResult.GetValue(zones)));
            var reports = ReportOptions.ForRate(run, parseResult.GetValue(slots), parseResult.GetValue(rate)) with { Duration = duration };
            IReadOnlyList<SimulatedEvent> events =
            [
                .. ProfiledHistory.Events(profile, ProfiledSlots.Synthetic(run, parseResult.GetValue(slots), profile.Zones.Count), reports),
            ];
            var added = parseResult.GetValue(newSensors);
            if (added > 0)
            {
                events = LoadStream.WithNewSensors(
                    events, profile, ProfiledSlots.Synthetic(run ^ 0x4E57, added, profile.Zones.Count), reports,
                    Start.AddSeconds(parseResult.GetValue(newAfter)));
            }

            events = SensorFaults.Apply(events, new SensorFaultOptions(
                run,
                parseResult.GetValue(skewed),
                TimeSpan.FromSeconds(parseResult.GetValue(maxSkew)),
                parseResult.GetValue(silent),
                Start.AddSeconds(parseResult.GetValue(silentAfter)),
                TimeSpan.FromSeconds(parseResult.GetValue(silentFor))));

            var plan = AnomalyPlanner.Plan(events, new AnomalyOptions(
                run, parseResult.GetValue(duplicates), parseResult.GetValue(late), parseResult.GetValue(invalid)));
            var text = string.Concat(plan.Deliveries.Select(delivery => JsonSerializer.Serialize(
                new { kind = delivery.Kind.ToString(), invalid = delivery.Invalid?.ToString(), body = DeliveryBody.Write(delivery, TimeSpan.Zero) },
                Json) + "\n"));
            await File.WriteAllTextAsync(file.FullName, text, cancellationToken);
            await stdout.WriteLineAsync(JsonSerializer.Serialize(
                new
                {
                    seed = run,
                    events = events.Count,
                    newSensorEvents = events.Count(e => e.SensorType == LoadStream.NewSensorType),
                    deliveries = plan.Deliveries.Count,
                    duplicates = plan.Count(DeliveryKind.Duplicate),
                    late = plan.Count(DeliveryKind.Late),
                    invalid = plan.Count(DeliveryKind.Invalid),
                    sha256 = SimulationWriter.Sha256(text),
                },
                Json));
            return ExitCodes.Success;
        });
        return command;
    }

    private static Option<int> Number(string name, string description, int fallback, int least)
    {
        Option<int> option = new(name) { Description = description, DefaultValueFactory = _ => fallback };
        option.Validators.Add(result =>
        {
            if (result.GetValue(option) < least)
            {
                result.AddError($"{name} must be at least {least}.");
            }
        });
        return option;
    }
}
