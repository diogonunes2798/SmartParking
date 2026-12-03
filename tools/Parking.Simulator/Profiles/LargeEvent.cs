namespace Parking.Simulator.Profiles;

/// <summary>A large event that fills a zone during [<paramref name="Start"/>, <paramref name="End"/>).</summary>
internal sealed record LargeEvent(int Zone, DateTimeOffset Start, DateTimeOffset End, int OccupancyPerMille);
