namespace Parking.Simulator.Realism;

/// <summary>
/// Occupations seen in a stream of reports: a slot going from free to occupied, and how long those
/// that end last. A slot already occupied at its first report is not counted.
/// </summary>
internal sealed class OccupationMeter
{
    private readonly Dictionary<Guid, (bool Occupied, DateTimeOffset? Since)> slots = [];
    private long completed;
    private TimeSpan total;

    public long Occupations { get; private set; }

    public TimeSpan MeanDuration => completed == 0 ? TimeSpan.Zero : total / completed;

    public void Add(Guid slot, bool occupied, DateTimeOffset at)
    {
        if (!slots.TryGetValue(slot, out var before))
        {
            slots[slot] = (occupied, null);
            return;
        }

        if (occupied && !before.Occupied)
        {
            Occupations++;
            slots[slot] = (true, at);
        }
        else if (!occupied && before.Occupied)
        {
            if (before.Since is { } since)
            {
                completed++;
                total += at - since;
            }

            slots[slot] = (false, null);
        }
    }
}
