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

if (ScenarioDefinition.Find(options!.Scenario, options.Rate) is not { } found)
{
    await Console.Error.WriteLineAsync($"Scenario {options.Scenario} is not defined.");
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

// The mixed load (E2, E3) needs the pool of drivers, vehicles and free slots that the script took from the dataset: one
// session open per candidate, none twice, with a margin for the ticks of the run.
IReadOnlyList<SessionCandidate> candidates = [];
IReadOnlyList<Guid> parkIds = [];
if (definition.AvailabilityRate > 0 || definition.SessionOpenRate > 0)
{
    if (options.Pool is null)
    {
        await Console.Error.WriteLineAsync($"{definition.Id} has a mixed load: --pool is required.");
        return 2;
    }

    candidates = SessionCandidate.Read(options.Pool);
    var needed = (long)Math.Ceiling(definition.SessionOpenRate * (decimal)(definition.WarmUp + definition.Duration).TotalSeconds) + 10;
    if (candidates.Count < needed)
    {
        await Console.Error.WriteLineAsync($"The pool has {candidates.Count} candidates and {definition.Id} opens up to {needed} sessions.");
        return 2;
    }

    parkIds = await new CatalogueReader(clients.CreateClient(EventScenario.ClientName), new TokenSource(issuer, "ParkOperator", real))
        .ReadParkIdsAsync(CancellationToken.None);
}

var tally = new RunTally(plan.DuplicatedIds);
var runStarted = clock.Now;
var scenario = new EventScenario(definition, plan, clients, new TokenSource(issuer, "Sensor", real), tally).Create();
var reportFolder = Path.Combine(options.Output.DirectoryName!, Path.GetFileNameWithoutExtension(options.Output.Name) + "-nbomber");
var mix = new MixScenarios(definition, parkIds, candidates, clients, new TokenSource(issuer, "Driver", real), issuer, clock, tally).Create();
var stats = NBomberRunner.RegisterScenarios([scenario, .. mix]).WithReportFolder(reportFolder).Run();

await tally.WaitForAnswersAsync(TimeSpan.FromSeconds(15));

// What the measured phase sent, in events of the target rate: the validity of a run is judged on it (F5-MED).
var sensors = stats.ScenarioStats.Single(scenarioStats => scenarioStats.ScenarioName == definition.Id);
var measuredEventsPerSecond = (sensors.Ok.Request.Count + sensors.Fail.Request.Count) / definition.Duration.TotalSeconds / plan.DeliveriesPerEvent;

var report = new
{
    scenario = definition.Id,
    kind = options.Kind,
    commit = options.Commit,
    uncommittedChanges = options.Uncommitted,
    seed = options.Seed,
    simulatedStart = start.ToString("O"),
    simulatedRunStart = runStarted.ToString("O"),
    clockOffset = options.ClockOffset.ToString("c"),
    eventsPerSecond = definition.EventsPerSecond,
    deliveriesPerSecond = (double)definition.EventsPerSecond * plan.DeliveriesPerEvent,
    measuredEventsPerSecond,
    lastEventSentAtUtc = tally.LastEventSentAt?.ToString("O"),
    warmUpSeconds = definition.WarmUp.TotalSeconds,
    durationSeconds = definition.Duration.TotalSeconds,
    slots = catalogue.Count,
    plan = new { deliveries = plan.Deliveries.Count, sha256 = plan.Sha256, latePerMille = options.LatePerMille },
    byKind = tally.Summary(),
    // The tally counts every delivery, the warm-up included; the NBomber statistics leave the warm-up out.
    notAsExpected = tally.NotAsExpected,
    unanswered = tally.Unanswered,
    noAnswer = tally.NoAnswer,
    mismatches = tally.Mismatches,
    mix = new { availabilityPerHundred = definition.AvailabilityPerHundred, sessionOpensPerHundred = definition.SessionOpensPerHundred, pool = candidates.Count },
    // One entry per scenario of the run: the sensor events, then the availability reads and the session opens of the mix.
    nbomber = stats.ScenarioStats.Select(scenarioStats => new
    {
        scenario = scenarioStats.ScenarioName,
        ok = scenarioStats.Ok.Request.Count,
        fail = scenarioStats.Fail.Request.Count,
        p50Ms = scenarioStats.Ok.Latency.Percent50,
        p95Ms = scenarioStats.Ok.Latency.Percent95,
        p99Ms = scenarioStats.Ok.Latency.Percent99,
        maxMs = scenarioStats.Ok.Latency.MaxMs,
    }).ToList(),
};

// Created only now, so a run that fails leaves no file; CreateNew never overwrites one.
await using (var file = new FileStream(options.Output.FullName, FileMode.CreateNew, FileAccess.Write))
{
    await JsonSerializer.SerializeAsync(file, report, new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true });
}

Console.WriteLine($"Written {options.Output.FullName}");
return tally.NotAsExpected == 0 && tally.Unanswered == 0 && stats.ScenarioStats.All(scenarioStats => scenarioStats.Fail.Request.Count == 0) ? 0 : 1;
