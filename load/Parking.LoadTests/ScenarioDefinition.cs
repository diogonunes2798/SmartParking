namespace Parking.LoadTests;

/// <summary>
/// A scenario of the specification (section 12). <paramref name="EventsPerSecond"/> is the rate of
/// deliveries; the 2 % of duplicates, late events and invalid messages are among them.
/// </summary>
internal sealed record ScenarioDefinition(
    string Id, decimal EventsPerSecond, TimeSpan Duration, TimeSpan WarmUp, int AvailabilityPerHundred = 0, int SessionOpensPerHundred = 0)
{
    /// <summary>Availability reads per second of the mixed load (F5-LOAD-MIX): a share of the sensor deliveries' rate.</summary>
    public decimal AvailabilityRate => EventsPerSecond * AvailabilityPerHundred / 100;

    /// <summary>Session opens per second of the mixed load.</summary>
    public decimal SessionOpenRate => EventsPerSecond * SessionOpensPerHundred / 100;

    /// <summary>For every hundred sensor deliveries of E2 and E3: ten availability reads and one session open (F5-LOAD-MIX).</summary>
    private const int MixAvailability = 10;
    private const int MixSessionOpens = 1;

    /// <summary>The load of E2 and the reference of the others (spec section 12).</summary>
    public const decimal NominalRate = 17m;

    /// <summary>The rate of F1-BACKLOG; scripts/run-f1.ps1 turns a backlog size into a duration with it.</summary>
    private const decimal BacklogRate = 300m;

    public static readonly TimeSpan DefaultWarmUp = TimeSpan.FromMinutes(5);

    /// <summary>One step of the arrival-rate staircase of F1 (F5-F1-RAMP); the only scenario whose rate the caller gives.</summary>
    public const string RampId = "F1-RAMP";

    private static readonly TimeSpan RampStepDuration = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan RampStepWarmUp = TimeSpan.FromSeconds(30);

    public static ScenarioDefinition? Find(string id, decimal? rampRate = null) => id switch
    {
        RampId when rampRate is { } rate => new ScenarioDefinition(RampId, rate, RampStepDuration, RampStepWarmUp, MixAvailability, MixSessionOpens),
        "E1" => new ScenarioDefinition("E1", NominalRate / 2, TimeSpan.FromMinutes(30), DefaultWarmUp),
        "E2" => new ScenarioDefinition("E2", NominalRate, TimeSpan.FromHours(1), DefaultWarmUp, MixAvailability, MixSessionOpens),
        "E3" => new ScenarioDefinition("E3", NominalRate * 10, TimeSpan.FromMinutes(15), DefaultWarmUp, MixAvailability, MixSessionOpens),
        // Not a measurement: fills stream:occupancy while the workers are stopped, for the drain of F1 (F5-F1).
        "F1-BACKLOG" => new ScenarioDefinition("F1-BACKLOG", BacklogRate, TimeSpan.FromSeconds(100), TimeSpan.Zero),
        _ => null,
    };
}
