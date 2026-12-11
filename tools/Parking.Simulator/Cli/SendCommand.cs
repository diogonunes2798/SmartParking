using System.CommandLine;
using System.Globalization;
using System.Text.Json;
using Parking.Simulator.Sending;

namespace Parking.Simulator.Cli;

/// <summary>
/// <c>send</c>: runs <see cref="SensorLoad"/> against a running API and writes what it measured to a
/// new file (F4-I1). The JWT signing key comes from the <c>PARKING_JWT_SIGNING_KEY</c> environment
/// variable, never from the command line, and is not written anywhere. Exit code 1 when anything
/// failed, after the result is written.
/// </summary>
internal static class SendCommand
{
    public const string SigningKeyVariable = "PARKING_JWT_SIGNING_KEY";

    private static readonly JsonSerializerOptions ResultJson = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public static Command Create()
    {
        Option<string> baseUrl = new("--base-url") { Description = "API address, e.g. https://localhost:8443", Required = true };
        Option<FileInfo> ca = new("--ca") { Description = "Certificate authority of the API's certificate" };
        Option<double> rate = new("--rate") { Description = "Events per second", DefaultValueFactory = _ => 17 };
        Option<int> duration = new("--duration-seconds") { Description = "Length of the run", DefaultValueFactory = _ => 180 };
        Option<int> changeAfter = new("--change-after-seconds") { Description = "When the new sensor type appears", DefaultValueFactory = _ => 60 };
        Option<int> oldSlots = new("--old-slots") { Description = "magnetic-v1 slots", DefaultValueFactory = _ => 20 };
        Option<int> newSensors = new("--new-sensors") { Description = "multi-v2 sensors on new slots", DefaultValueFactory = _ => 3 };
        Option<int> probeMs = new("--probe-interval-ms") { Description = "Probe interval", DefaultValueFactory = _ => 100 };
        Option<int> timeoutMs = new("--timeout-ms") { Description = "Longest wait for an answer", DefaultValueFactory = _ => 1000 };
        Option<FileInfo> output = new("--out") { Description = "Result file; must not exist", Required = true };
        Option<string> commit = new("--commit") { Description = "Commit of the system under test", Required = true };
        Option<string> scenario = new("--scenario") { Description = "Scenario recorded in the result", DefaultValueFactory = _ => "I1" };
        Option<string> variant = new("--variant") { Description = "Variant under test, recorded in the result (H, VPG or VMG)", DefaultValueFactory = _ => "H" };
        Option<bool> uncommitted = new("--uncommitted") { Description = "The working tree had changes" };
        Option<string> clockOffset = new("--clock-offset") { Description = "Offset of the API's simulated clock, e.g. -11.06:00:00", DefaultValueFactory = _ => "00:00:00" };

        Command send = new("send", "Send events and probe the API while a new sensor type is introduced (I1)")
        {
            baseUrl, ca, rate, duration, changeAfter, oldSlots, newSensors, probeMs, timeoutMs, output, commit, uncommitted, scenario, clockOffset, variant,
        };
        send.SetAction(async (parseResult, cancellationToken) =>
        {
            var stdout = parseResult.InvocationConfiguration.Output;
            var stderr = parseResult.InvocationConfiguration.Error;
            var key = Environment.GetEnvironmentVariable(SigningKeyVariable);
            if (string.IsNullOrEmpty(key))
            {
                await stderr.WriteLineAsync($"{SigningKeyVariable} is not set.");
                return ExitCodes.ValidationFailed;
            }

            var options = new SendOptions(
                parseResult.GetValue(rate),
                TimeSpan.FromSeconds(parseResult.GetValue(duration)),
                TimeSpan.FromSeconds(parseResult.GetValue(changeAfter)),
                parseResult.GetValue(oldSlots),
                parseResult.GetValue(newSensors),
                TimeSpan.FromMilliseconds(parseResult.GetValue(probeMs)),
                TimeSpan.FromMilliseconds(parseResult.GetValue(timeoutMs)));
            if (options.EventsPerSecond <= 0 || (options.NewSensors > 0 && options.ChangeAfter >= options.Duration) || options.OldSlots < 1 || options.NewSensors < 0
                || options.ProbeInterval <= TimeSpan.Zero || options.Timeout <= TimeSpan.Zero)
            {
                await stderr.WriteLineAsync("The rate, slots, interval and timeout must be positive, and any new sensor introduced inside the run.");
                return ExitCodes.ValidationFailed;
            }

            if (!TimeSpan.TryParseExact(parseResult.GetValue(clockOffset), "c", CultureInfo.InvariantCulture, out var offset))
            {
                await stderr.WriteLineAsync("--clock-offset must be written as [-][d.]hh:mm:ss.");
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
            var result = await new SensorLoad(api, new IssuerTokens(key, TimeProvider.System), TimeProvider.System, offset)
                .RunAsync(options, cancellationToken);
            var report = new
            {
                scenario = parseResult.GetValue(scenario),
                variant = parseResult.GetValue(variant),
                kind = "formative",
                startedAtUtc = startedAt,
                commit = parseResult.GetValue(commit),
                uncommittedChanges = parseResult.GetValue(uncommitted),
                clockOffset = offset.ToString("c"),
                eventsPerSecond = options.EventsPerSecond,
                timeoutMs = options.Timeout.TotalMilliseconds,
                result,
            };
            // Created only now, so a run that fails leaves no file; CreateNew never overwrites one.
            await using (var file = new FileStream(target.FullName, FileMode.CreateNew, FileAccess.Write))
            {
                await JsonSerializer.SerializeAsync(file, report, ResultJson, cancellationToken);
            }

            await stdout.WriteLineAsync(JsonSerializer.Serialize(report, ResultJson));
            return result.Failures.Count == 0 ? ExitCodes.Success : ExitCodes.Failure;
        });
        return send;
    }
}
