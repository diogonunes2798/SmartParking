using System.CommandLine;
using System.Security.Cryptography;
using System.Text;
using Parking.Simulator.Generation;
using Parking.Simulator.Profiles;

namespace Parking.Simulator.Cli;

/// <summary>
/// <c>profile</c>: writes the demand profiles of a seed and, optionally, the reports that follow
/// them (NDJSON). Prints the SHA-256 of each file, to be recorded with the seed. Files are new.
/// </summary>
internal static class ProfileCommand
{
    public static Command Create()
    {
        Option<int> seed = new("--seed") { Description = "Generator seed (record it with the run)", Required = true };
        Option<DateTimeOffset> start = SimulatorCommand.InstantOption("--start", "First day of the window (UTC midnight), ISO 8601");
        start.Required = true;
        Option<int> days = Positive("--days", "Length of the window", 7);
        Option<int> zones = Positive("--zones", "Zones", 10);
        Option<int> slots = Positive("--slots", "Slots of the events", 100);
        Option<int> reportSeconds = new("--report-seconds") { Description = "Seconds between a sensor's reports", DefaultValueFactory = _ => 300 };
        reportSeconds.Validators.Add(result =>
        {
            if (result.GetValue(reportSeconds) < 20)
            {
                result.AddError("--report-seconds must be at least 20.");
            }
        });
        Option<FileInfo> output = new("--out") { Description = "Profiles, JSON; must not exist", Required = true };
        Option<FileInfo> eventsOutput = new("--events-out") { Description = "Reports, NDJSON in time order; must not exist" };

        Command command = new("profile", "Generate the demand profiles per zone and, optionally, their events")
        {
            seed, start, days, zones, slots, reportSeconds, output, eventsOutput,
        };
        command.SetAction(async (parseResult, cancellationToken) =>
        {
            var stdout = parseResult.InvocationConfiguration.Output;
            var stderr = parseResult.InvocationConfiguration.Error;
            var profileFile = parseResult.GetValue(output)!;
            var eventsFile = parseResult.GetValue(eventsOutput);
            if (profileFile.Exists || eventsFile is { Exists: true })
            {
                await stderr.WriteLineAsync("--out and --events-out must not exist.");
                return ExitCodes.ValidationFailed;
            }

            var profile = DemandProfiles.Generate(new ProfileOptions(
                parseResult.GetValue(seed), parseResult.GetValue(start), parseResult.GetValue(days), parseResult.GetValue(zones)));
            var json = DemandProfileWriter.ToJson(profile);
            await File.WriteAllTextAsync(profileFile.FullName, json, cancellationToken);
            await stdout.WriteLineAsync($"profile {SimulationWriter.Sha256(json)}");

            if (eventsFile is not null)
            {
                var reports = ProfiledHistory.Events(
                    profile,
                    ProfiledSlots.Synthetic(profile.Seed, parseResult.GetValue(slots), profile.Zones.Count),
                    new ReportOptions(profile.Seed, TimeSpan.FromSeconds(parseResult.GetValue(reportSeconds))));
                var hash = await WriteAsync(eventsFile, reports, cancellationToken);
                await stdout.WriteLineAsync($"events {hash}");
            }

            return ExitCodes.Success;
        });
        return command;
    }

    /// <summary>Line by line, so a large window does not have to fit in memory.</summary>
    private static async Task<string> WriteAsync(FileInfo file, IEnumerable<SimulatedEvent> events, CancellationToken cancellationToken)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using var stream = new FileStream(file.FullName, FileMode.CreateNew);
        foreach (var simulated in events)
        {
            var line = Encoding.UTF8.GetBytes(SimulationWriter.ToNdjson([simulated]));
            hash.AppendData(line);
            await stream.WriteAsync(line, cancellationToken);
        }

        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    private static Option<int> Positive(string name, string description, int fallback)
    {
        Option<int> option = new(name) { Description = description, DefaultValueFactory = _ => fallback };
        option.Validators.Add(result =>
        {
            if (result.GetValue(option) < 1)
            {
                result.AddError($"{name} must be at least 1.");
            }
        });
        return option;
    }
}
