using Parking.Simulator.Generation;

namespace Parking.Simulator.Anomalies;

/// <summary>
/// Adds anomalies to a stream of events in time order. The counts are exact, round(rate x events),
/// and the seed chooses which events. A late event is sent after the next event of its slot, which
/// itself is sent on time, so each one is exactly one inversion (A3). Duplicates repeat other events
/// (A2) and invalid messages are added on top, with new ids, so neither changes the expected state.
/// </summary>
internal static class AnomalyPlanner
{
    public static AnomalyPlan Plan(IReadOnlyList<SimulatedEvent> events, AnomalyOptions options)
    {
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentOutOfRangeException.ThrowIfZero(events.Count);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.MaxDisplacement);

        var random = new SplitMix64(unchecked((ulong)(long)options.Seed) ^ 0xA40_A11E5UL);
        var count = events.Count;

        var next = NextOfSlot(events);
        var late = ChooseLate(next, Share(count, options.LatePerMille), random);
        var duplicated = Choose([.. Enumerable.Range(0, count).Where(i => !late.Contains(i))], Share(count, options.DuplicatePerMille), random);

        // Ordered by position, then by what goes first at a position, then by creation.
        var sends = new List<(int At, int Rank, int Sequence, Delivery Delivery)>(count + (count / 50));
        for (var i = 0; i < count; i++)
        {
            if (late.Contains(i))
            {
                sends.Add((next[i] + Displacement(options, random) - 1, 1, sends.Count, new Delivery(DeliveryKind.Late, events[i], null)));
            }
            else
            {
                sends.Add((i, 0, sends.Count, new Delivery(DeliveryKind.Valid, events[i], null)));
            }
        }

        foreach (var i in duplicated.Order())
        {
            sends.Add((i + Displacement(options, random), 2, sends.Count, new Delivery(DeliveryKind.Duplicate, events[i], null)));
        }

        AddInvalid(sends, events, Share(count, options.InvalidPerMille), random);

        return new AnomalyPlan([.. sends.OrderBy(s => s.At).ThenBy(s => s.Rank).ThenBy(s => s.Sequence).Select(s => s.Delivery)]);
    }

    /// <summary>round(rate x count), half up, in integers.</summary>
    private static int Share(int count, int perMille)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(perMille);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(perMille, 1000);
        return (int)((((long)count * perMille) + 500) / 1000);
    }

    private static int Displacement(AnomalyOptions options, SplitMix64 random) => (int)random.NextInclusive(options.MaxDisplacement);

    /// <summary>For each event, the position of the next event of its slot, or -1.</summary>
    private static int[] NextOfSlot(IReadOnlyList<SimulatedEvent> events)
    {
        var next = new int[events.Count];
        var following = new Dictionary<Guid, int>();
        for (var i = events.Count - 1; i >= 0; i--)
        {
            next[i] = following.GetValueOrDefault(events[i].SlotId, -1);
            following[events[i].SlotId] = i;
        }

        return next;
    }

    private static HashSet<int> ChooseLate(int[] next, int wanted, SplitMix64 random)
    {
        var previous = new int[next.Length];
        Array.Fill(previous, -1);
        for (var i = 0; i < next.Length; i++)
        {
            if (next[i] >= 0)
            {
                previous[next[i]] = i;
            }
        }

        int[] candidates = [.. Enumerable.Range(0, next.Length).Where(i => next[i] >= 0)];
        var chosen = new HashSet<int>();
        for (var i = 0; i < candidates.Length && chosen.Count < wanted; i++)
        {
            var pick = Take(candidates, i, random);

            // Neither neighbour in the slot is late, so the one sent after this one is on time.
            if (!chosen.Contains(next[pick]) && !chosen.Contains(previous[pick]))
            {
                chosen.Add(pick);
            }
        }

        return chosen.Count == wanted
            ? chosen
            : throw new InvalidOperationException($"Only {chosen.Count} of {wanted} events can be sent out of order: too few events per slot.");
    }

    private static HashSet<int> Choose(int[] candidates, int wanted, SplitMix64 random)
    {
        if (wanted > candidates.Length)
        {
            throw new InvalidOperationException($"Cannot choose {wanted} of {candidates.Length} events.");
        }

        var chosen = new HashSet<int>();
        for (var i = 0; i < wanted; i++)
        {
            chosen.Add(Take(candidates, i, random));
        }

        return chosen;
    }

    /// <summary>One step of a Fisher-Yates shuffle: the item that lands at <paramref name="position"/>.</summary>
    private static int Take(int[] items, int position, SplitMix64 random)
    {
        var other = position + (int)random.NextInclusive(items.Length - position) - 1;
        (items[position], items[other]) = (items[other], items[position]);
        return items[position];
    }

    private static void AddInvalid(
        List<(int At, int Rank, int Sequence, Delivery Delivery)> sends, IReadOnlyList<SimulatedEvent> events, int wanted, SplitMix64 random)
    {
        var kinds = Enum.GetValues<InvalidKind>();
        for (var i = 0; i < wanted; i++)
        {
            var kind = kinds[i % kinds.Length];
            var at = (int)random.NextInclusive(events.Count) - 1;
            var source = events[(int)random.NextInclusive(events.Count) - 1] with { EventId = random.NextGuidV8() };
            var broken = kind switch
            {
                InvalidKind.UnknownSlot => source with { SlotId = random.NextGuidV8() },
                InvalidKind.SensorNotActive => source with { SensorId = OtherSensor(events, source, random) },
                _ => source,
            };
            sends.Add((at, 3, sends.Count, new Delivery(DeliveryKind.Invalid, broken, kind)));
        }
    }

    /// <summary>The sensor of another slot of the stream.</summary>
    private static Guid OtherSensor(IReadOnlyList<SimulatedEvent> events, SimulatedEvent source, SplitMix64 random)
    {
        var from = (int)random.NextInclusive(events.Count) - 1;
        for (var i = 0; i < events.Count; i++)
        {
            var other = events[(from + i) % events.Count];
            if (other.SlotId != source.SlotId)
            {
                return other.SensorId;
            }
        }

        throw new InvalidOperationException("A sensor that is not active needs a second slot.");
    }
}
