namespace Parking.Simulator.Generation;

/// <summary>
/// The events of a history: what <see cref="OccupancySimulation"/> gives with no perturbation, cut
/// at the end of the window. The same seed gives the same instants, states and event ids per slot
/// position, whatever the slot ids, which the API assigns anew after each reset (F4-J1).
/// </summary>
internal static class HistoryPlan
{
    public static IReadOnlyList<SimulatedEvent> Create(IReadOnlyList<SimulatedSlot> slots, HistoryOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.Days);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.EventsPerSlotPerDay);

        // Dwells average a day over the events per day; half as many again as the window needs,
        // so every slot reaches its end.
        var perSlot = (options.Days * options.EventsPerSlotPerDay * 3 / 2) + 10;
        var simulation = OccupancySimulation.Generate(slots, new SimulationOptions(
            options.Seed, options.Start, perSlot, TimeSpan.FromDays(1) / options.EventsPerSlotPerDay,
            DuplicateRate: 0, ReorderRate: 0, ReorderWindow: TimeSpan.Zero, RepeatRate: 0));
        return [.. simulation.Deliveries.Where(delivered => delivered.OccurredAt < options.End)];
    }
}
