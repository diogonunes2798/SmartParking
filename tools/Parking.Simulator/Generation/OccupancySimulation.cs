namespace Parking.Simulator.Generation;

/// <summary>
/// Deterministic generator of sensor events and of the state they must produce (guião F3, step 3).
/// The same slots and options always give the same deliveries, byte for byte.
/// </summary>
internal static class OccupancySimulation
{
    public static SimulationResult Generate(IReadOnlyList<SimulatedSlot> slots, SimulationOptions options)
    {
        ArgumentNullException.ThrowIfNull(slots);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentOutOfRangeException.ThrowIfNegative(options.EventsPerSlot);
        ArgumentOutOfRangeException.ThrowIfLessThan(options.MeanDwell, TimeSpan.FromMilliseconds(1));
        ArgumentOutOfRangeException.ThrowIfLessThan(options.ReorderWindow, TimeSpan.Zero);
        EnsureRate(options.DuplicateRate, nameof(options.DuplicateRate));
        EnsureRate(options.ReorderRate, nameof(options.ReorderRate));
        EnsureRate(options.RepeatRate, nameof(options.RepeatRate));

        var random = new SplitMix64(unchecked((ulong)(long)options.Seed));
        var events = GenerateEvents(slots, options, random);
        var deliveries = Deliver(events, options, random);
        return new SimulationResult(deliveries, ExpectedStates(slots, events));
    }

    private static List<SimulatedEvent> GenerateEvents(IReadOnlyList<SimulatedSlot> slots, SimulationOptions options, SplitMix64 random)
    {
        // Whole milliseconds, so the API's UTC millisecond format round-trips every instant.
        var start = new DateTimeOffset(options.Start.UtcTicks - (options.Start.UtcTicks % TimeSpan.TicksPerMillisecond), TimeSpan.Zero);
        var maxDwellMs = 2 * (long)options.MeanDwell.TotalMilliseconds;
        List<SimulatedEvent> events = [];

        foreach (var slot in slots)
        {
            var occurredAt = start;
            var state = OccupancyStates.Free;
            for (var i = 0; i < options.EventsPerSlot; i++)
            {
                // Every draw happens on every iteration, so one option never shifts the others' draws.
                occurredAt = occurredAt.AddMilliseconds(random.NextInclusive(maxDwellMs));
                var repeat = random.NextDouble() < options.RepeatRate && i > 0;
                state = repeat ? state : Toggle(state);
                events.Add(new SimulatedEvent(random.NextGuidV8(), slot.SensorId, slot.SlotId, state, occurredAt, options.SensorType));
            }
        }

        return events;
    }

    private static List<SimulatedEvent> Deliver(List<SimulatedEvent> events, SimulationOptions options, SplitMix64 random)
    {
        var windowMs = Math.Max(1, (long)options.ReorderWindow.TotalMilliseconds);
        List<(DateTimeOffset SendAt, int Sequence, SimulatedEvent Event)> sends = [];

        foreach (var simulated in events)
        {
            var delayed = random.NextDouble() < options.ReorderRate;
            var delay = random.NextInclusive(windowMs);
            var duplicated = random.NextDouble() < options.DuplicateRate;
            var duplicateDelay = random.NextInclusive(windowMs);

            var sendAt = delayed ? simulated.OccurredAt.AddMilliseconds(delay) : simulated.OccurredAt;
            sends.Add((sendAt, sends.Count, simulated));
            if (duplicated)
            {
                sends.Add((sendAt.AddMilliseconds(duplicateDelay), sends.Count, simulated));
            }
        }

        return [.. sends.OrderBy(s => s.SendAt).ThenBy(s => s.Sequence).Select(s => s.Event)];
    }

    private static Dictionary<Guid, ExpectedSlotState> ExpectedStates(IReadOnlyList<SimulatedSlot> slots, List<SimulatedEvent> events)
    {
        var latest = new Dictionary<Guid, SimulatedEvent>();
        foreach (var simulated in events)
        {
            if (!latest.TryGetValue(simulated.SlotId, out var current) || EventOrder.Compare(simulated, current) > 0)
            {
                latest[simulated.SlotId] = simulated;
            }
        }

        return slots.ToDictionary(
            slot => slot.SlotId,
            slot => latest.TryGetValue(slot.SlotId, out var last)
                ? new ExpectedSlotState(slot.SlotId, last.Type, last.EventId, last.OccurredAt)
                : new ExpectedSlotState(slot.SlotId, OccupancyStates.Free, null, null));
    }

    private static string Toggle(string state) =>
        state == OccupancyStates.Free ? OccupancyStates.Occupied : OccupancyStates.Free;

    private static void EnsureRate(double rate, string name)
    {
        if (rate is < 0 or > 1 || double.IsNaN(rate))
        {
            throw new ArgumentOutOfRangeException(name, rate, "A rate must be between 0 and 1.");
        }
    }
}
