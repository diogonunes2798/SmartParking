namespace Parking.Simulator.Profiles;

/// <summary>Daily and weekly demand per zone, with the large events of the window (guião F5, step 3).</summary>
internal sealed record DemandProfile(
    int Seed,
    DateTimeOffset Start,
    int Days,
    IReadOnlyList<ZoneProfile> Zones,
    IReadOnlyList<LargeEvent> LargeEvents)
{
    /// <summary>How long after a large event its <see cref="LargeEvent.AfterPerMille"/> applies.</summary>
    public static readonly TimeSpan Aftermath = TimeSpan.FromHours(1);

    public DateTimeOffset End => Start.AddDays(Days);

    /// <summary>The target occupancy of a zone at an instant: a large event's or its aftermath's, else the curve of that day and hour.</summary>
    public int OccupancyPerMille(int zone, DateTimeOffset instant)
    {
        // A loop, not LINQ: the history calls this once per event, millions of times.
        foreach (var large in LargeEvents)
        {
            if (large.Zone == zone && instant >= large.Start && instant < large.End + Aftermath)
            {
                return instant < large.End ? large.OccupancyPerMille : large.AfterPerMille;
            }
        }

        var utc = instant.UtcDateTime;
        return Zones[zone].Curve(utc.DayOfWeek)[utc.Hour];
    }

    /// <summary>Whether a large event of the zone ended after <paramref name="after"/> and by <paramref name="by"/>.</summary>
    public bool LargeEventEnded(int zone, DateTimeOffset after, DateTimeOffset by)
    {
        foreach (var large in LargeEvents)
        {
            if (large.Zone == zone && large.End > after && large.End <= by)
            {
                return true;
            }
        }

        return false;
    }
}
