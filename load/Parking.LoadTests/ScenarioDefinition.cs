namespace Parking.LoadTests;

/// <summary>
/// A scenario of the specification (section 12). <paramref name="EventsPerSecond"/> is the rate of
/// deliveries; the 2 % of duplicates, late events and invalid messages are among them.
/// </summary>
internal sealed record ScenarioDefinition(string Id, decimal EventsPerSecond, TimeSpan Duration, TimeSpan WarmUp)
{
    /// <summary>The load of E2 and the reference of the others (spec section 12).</summary>
    public const decimal NominalRate = 17m;

    public static readonly TimeSpan DefaultWarmUp = TimeSpan.FromMinutes(5);

    public static ScenarioDefinition? Find(string id) => id switch
    {
        "E1" => new ScenarioDefinition("E1", NominalRate / 2, TimeSpan.FromMinutes(30), DefaultWarmUp),
        _ => null,
    };
}
