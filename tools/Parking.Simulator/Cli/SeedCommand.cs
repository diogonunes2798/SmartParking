using System.CommandLine;
using System.Text.Json;
using Parking.Simulator.Generation;
using Parking.Simulator.Sending;

namespace Parking.Simulator.Cli;

/// <summary>
/// <c>seed</c>: runs <see cref="HistorySeeder"/> against a running API and writes what it did to a
/// new file (F4-J1). The JWT signing key comes from the <c>PARKING_JWT_SIGNING_KEY</c> environment
/// variable and is not written anywhere. Exit code 1 when anything failed, after the result is
/// written. The window must be in the past, or the API rejects its events.
/// </summary>
internal static class SeedCommand
{
    private static readonly JsonSerializerOptions ResultJson = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public static Command Create()
    {
        Option<string> baseUrl = new("--base-url") { Description = "API address, e.g. https://localhost:8443", Required = true };
        Option<FileInfo> ca = new("--ca") { Description = "Certificate authority of the API's certificate" };
        Option<int> seed = new("--seed") { Description = "Generator seed (record it with the run)", Required = true };
        Option<DateTimeOffset> start = SimulatorCommand.InstantOption("--start", "First instant of the window, ISO 8601");
        start.Required = true;
        Option<int> days = new("--days") { Description = "Length of the window", DefaultValueFactory = _ => 120 };
        Option<int> slots = new("--slots") { Description = "Slots with history", DefaultValueFactory = _ => 200 };
        Option<int> perDay = new("--events-per-day") { Description = "Events per slot and day", DefaultValueFactory = _ => 12 };
        Option<int> concurrency = new("--concurrency") { Description = "Requests at a time", DefaultValueFactory = _ => 32 };
        Option<FileInfo> output = new("--out") { Description = "Result file; must not exist", Required = true };
        Option<string> commit = new("--commit") { Description = "Commit of the system under test", Required = true };
        Option<bool> uncommitted = new("--uncommitted") { Description = "The working tree had changes" };

        Command command = new("seed", "Register slots and send their history through the API (J1)")
        {
            baseUrl, ca, seed, start, days, slots, perDay, concurrency, output, commit, uncommitted,
        };
        command.SetAction(async (parseResult, cancellationToken) =>
        {
            var stdout = parseResult.InvocationConfiguration.Output;
            var stderr = parseResult.InvocationConfiguration.Error;
            var options = new HistoryOptions(
                parseResult.GetValue(seed), parseResult.GetValue(start), parseResult.GetValue(days),
                parseResult.GetValue(slots), parseResult.GetValue(perDay));
            var parallel = parseResult.GetValue(concurrency);
            if (options.Days < 1 || options.Slots < 1 || options.EventsPerSlotPerDay < 1 || parallel < 1)
            {
                await stderr.WriteLineAsync("The days, slots, events per day and concurrency must be positive.");
                return ExitCodes.ValidationFailed;
            }

            if (options.End > TimeProvider.System.GetUtcNow())
            {
                await stderr.WriteLineAsync("The window must not end in the future.");
                return ExitCodes.ValidationFailed;
            }

            var key = Environment.GetEnvironmentVariable(SendCommand.SigningKeyVariable);
            if (string.IsNullOrEmpty(key))
            {
                await stderr.WriteLineAsync($"{SendCommand.SigningKeyVariable} is not set.");
                return ExitCodes.ValidationFailed;
            }

            var target = parseResult.GetValue(output)!;
            if (target.Exists || !Uri.TryCreate(parseResult.GetValue(baseUrl), UriKind.Absolute, out var address))
            {
                await stderr.WriteLineAsync("--out must not exist yet and --base-url must be an absolute address.");
                return ExitCodes.ValidationFailed;
            }

            using var handler = ApiConnection.Handler(parseResult.GetValue(ca));
            using var api = new HttpClient(handler) { BaseAddress = address };
            var startedAt = TimeProvider.System.GetUtcNow();
            var result = await new HistorySeeder(api, new IssuerTokens(key, TimeProvider.System), TimeProvider.System)
                .RunAsync(options, parallel, cancellationToken);
            var report = new
            {
                scenario = "J1",
                kind = "formative",
                startedAtUtc = startedAt,
                commit = parseResult.GetValue(commit),
                uncommittedChanges = parseResult.GetValue(uncommitted),
                history = options,
                concurrency = parallel,
                result,
            };
            await using (var file = new FileStream(target.FullName, FileMode.CreateNew, FileAccess.Write))
            {
                await JsonSerializer.SerializeAsync(file, report, ResultJson, cancellationToken);
            }

            await stdout.WriteLineAsync(JsonSerializer.Serialize(report, ResultJson));
            return result.Failed == 0 ? ExitCodes.Success : ExitCodes.Failure;
        });
        return command;
    }
}
