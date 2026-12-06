using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using NBomber.CSharp;
using Parking.LoadTests;
using Parking.Simulator.Cli;
using Parking.Simulator.Sending;

if (!LoadArguments.TryParse(args, out var options, out var error))
{
    await Console.Error.WriteLineAsync(error);
    return 2;
}

var key = Environment.GetEnvironmentVariable("PARKING_JWT_SIGNING_KEY");
if (string.IsNullOrEmpty(key))
{
    await Console.Error.WriteLineAsync("PARKING_JWT_SIGNING_KEY is not set.");
    return 2;
}

if (ScenarioDefinition.Find(options!.Scenario) is not { } found)
{
    await Console.Error.WriteLineAsync($"Scenario {options.Scenario} is not defined yet.");
    return 2;
}

var definition = found with { Duration = options.Duration ?? found.Duration, WarmUp = options.WarmUp ?? found.WarmUp };
var real = TimeProvider.System;
var clock = new SimulatedClock(options.ClockOffset, real);
var issuer = new IssuerTokens(key, real);

var services = new ServiceCollection();
services.AddHttpClient(EventScenario.ClientName, client =>
    {
        client.BaseAddress = options.BaseUrl;
        client.Timeout = TimeSpan.FromSeconds(10);
    })
    .ConfigurePrimaryHttpMessageHandler(() =>
    {
        var handler = ApiConnection.Handler(options.Authority);
        handler.MaxConnectionsPerServer = 512;
        return handler;
    });
await using var provider = services.BuildServiceProvider();
var clients = provider.GetRequiredService<IHttpClientFactory>();

var catalogue = await new CatalogueReader(clients.CreateClient(EventScenario.ClientName), new TokenSource(issuer, "ParkOperator", real))
    .ReadAsync(CancellationToken.None);

// The first event is a minute after now, on a whole second, unless the run is told its start.
var start = options.Start ?? DateTimeOffset.FromUnixTimeSeconds(clock.Now.AddMinutes(1).ToUnixTimeSeconds());
var plan = RunPlan.Build(options.Seed, catalogue, definition.EventsPerSecond, definition.WarmUp + definition.Duration, start, options.LatePerMille);
if (start - clock.Now is { } wait && wait > TimeSpan.Zero)
{
    await Task.Delay(wait, real);
}

var tally = new RunTally();
var runStarted = clock.Now;
var scenario = new EventScenario(definition, plan, clients, new TokenSource(issuer, "Sensor", real), tally).Create();
var reportFolder = Path.Combine(options.Output.DirectoryName!, Path.GetFileNameWithoutExtension(options.Output.Name) + "-nbomber");
var stats = NBomberRunner.RegisterScenarios(scenario).WithReportFolder(reportFolder).Run();

await tally.WaitForAnswersAsync(TimeSpan.FromSeconds(15));
var scenarioStats = stats.ScenarioStats[0];
var report = new
{
    scenario = definition.Id,
    kind = "formative",
    commit = options.Commit,
    uncommittedChanges = options.Uncommitted,
    seed = options.Seed,
    simulatedStart = start.ToString("O"),
    simulatedRunStart = runStarted.ToString("O"),
    clockOffset = options.ClockOffset.ToString("c"),
    deliveriesPerSecond = definition.EventsPerSecond,
    warmUpSeconds = definition.WarmUp.TotalSeconds,
    durationSeconds = definition.Duration.TotalSeconds,
    slots = catalogue.Count,
    plan = new { deliveries = plan.Deliveries.Count, sha256 = plan.Sha256, latePerMille = options.LatePerMille },
    byKind = tally.Summary(),
    // The tally counts every delivery, the warm-up included; the NBomber statistics leave the warm-up out.
    notAsExpected = tally.NotAsExpected,
    unanswered = tally.Unanswered,
    mismatches = tally.Mismatches,
    nbomber = new
    {
        ok = scenarioStats.Ok.Request.Count,
        fail = scenarioStats.Fail.Request.Count,
        p50Ms = scenarioStats.Ok.Latency.Percent50,
        p95Ms = scenarioStats.Ok.Latency.Percent95,
        p99Ms = scenarioStats.Ok.Latency.Percent99,
        maxMs = scenarioStats.Ok.Latency.MaxMs,
    },
};

// Created only now, so a run that fails leaves no file; CreateNew never overwrites one.
await using (var file = new FileStream(options.Output.FullName, FileMode.CreateNew, FileAccess.Write))
{
    await JsonSerializer.SerializeAsync(file, report, new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true });
}

Console.WriteLine($"Written {options.Output.FullName}");
return tally.NotAsExpected == 0 && tally.Unanswered == 0 && scenarioStats.Fail.Request.Count == 0 ? 0 : 1;
