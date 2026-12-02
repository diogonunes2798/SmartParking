namespace Parking.Simulator.Generation;

/// <summary>
/// A history to seed (F4-J1): <paramref name="Slots"/> slots over [<paramref name="Start"/>,
/// <paramref name="Start"/> + <paramref name="Days"/>), with about
/// <paramref name="EventsPerSlotPerDay"/> events per slot and day.
/// </summary>
internal sealed record HistoryOptions(int Seed, DateTimeOffset Start, int Days, int Slots, int EventsPerSlotPerDay)
{
    public DateTimeOffset End => Start.AddDays(Days);
}
