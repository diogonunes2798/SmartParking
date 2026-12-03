namespace Parking.Simulator.Profiles;

/// <summary>
/// A large event that fills a zone during [<paramref name="Start"/>, <paramref name="End"/>). When it
/// ends, the zone's slots are decided again at once, against <paramref name="AfterPerMille"/> for one
/// hour, so hundreds of them are freed within a report interval (report section 7.1.3; F5-6A).
/// </summary>
internal sealed record LargeEvent(int Zone, DateTimeOffset Start, DateTimeOffset End, int OccupancyPerMille, int AfterPerMille = 400);
