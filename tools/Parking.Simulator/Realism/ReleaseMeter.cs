using Parking.Simulator.Profiles;

namespace Parking.Simulator.Realism;

/// <summary>
/// For each large event, the slots of its zone that were occupied at their last report before its end
/// and free at their first report within one interval after it. Reports come in time order.
/// </summary>
internal sealed class ReleaseMeter(IReadOnlyList<LargeEvent> events, IReadOnlyDictionary<Guid, int> zoneOfSlot, TimeSpan interval)
{
    private readonly Dictionary<Guid, (bool Occupied, DateTimeOffset At)> last = [];

    public Dictionary<LargeEvent, int> Freed { get; } = events.ToDictionary(large => large, _ => 0);

    public void Add(Guid slot, bool occupied, DateTimeOffset at)
    {
        if (!occupied && last.TryGetValue(slot, out var before) && before.Occupied)
        {
            foreach (var large in events)
            {
                if (large.Zone == zoneOfSlot[slot] && before.At < large.End && at >= large.End && at < large.End + interval)
                {
                    Freed[large]++;
                }
            }
        }

        last[slot] = (occupied, at);
    }
}
