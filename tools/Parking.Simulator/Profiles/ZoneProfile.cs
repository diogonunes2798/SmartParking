namespace Parking.Simulator.Profiles;

/// <summary>
/// The target occupancy of a zone, in per mille of its slots, for each UTC hour of a weekday, a
/// Saturday and a Sunday (Q13: day boundaries in UTC).
/// </summary>
internal sealed record ZoneProfile(int Zone, ZoneKind Kind, IReadOnlyList<int> Weekday, IReadOnlyList<int> Saturday, IReadOnlyList<int> Sunday)
{
    public IReadOnlyList<int> Curve(DayOfWeek day) => day switch
    {
        DayOfWeek.Saturday => Saturday,
        DayOfWeek.Sunday => Sunday,
        _ => Weekday,
    };
}
