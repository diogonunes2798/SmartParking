using Parking.Simulator.Generation;

namespace Parking.Simulator.Profiles;

/// <summary>
/// The periodic reports of every slot over the profile's window, streamed in time order (guião F5,
/// step 3). A report carries the slot's state, which usually repeats; the rate of events is
/// constant and the profile decides which share of them says "occupied". At each report the state is
/// drawn again from the zone's target with probability interval / <see cref="MemorySeconds"/>, so
/// the share follows the target at any report interval, and always at the first report after a large
/// event of the zone ends. Draws depend on the seed and the slot's position, never on its id, which
/// the catalogue assigns anew. Integer arithmetic only.
/// </summary>
internal static class ProfiledHistory
{
    /// <summary>
    /// About how long a slot keeps its state before the demand decides it again. Calibrated so a slot
    /// is occupied about 6 times a day (report table 9; F5-6A).
    /// </summary>
    private const int MemorySeconds = 2450;

    /// <summary>The most a report differs from the sensor's own schedule, and never more than 1 % of the interval.</summary>
    private const int MaxJitterMs = 10_000;

    public static IEnumerable<SimulatedEvent> Events(DemandProfile profile, IReadOnlyList<ProfiledSlot> slots, ReportOptions options)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(slots);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentOutOfRangeException.ThrowIfLessThan(options.ReportInterval, TimeSpan.FromSeconds(1));

        return Iterate(profile, slots, options);
    }

    private static IEnumerable<SimulatedEvent> Iterate(DemandProfile profile, IReadOnlyList<ProfiledSlot> slots, ReportOptions options)
    {
        var intervalMs = (long)options.ReportInterval.TotalMilliseconds;
        var redrawPerMille = (int)Math.Min(1000, intervalMs / MemorySeconds);
        var jitterMs = Math.Min(MaxJitterMs, intervalMs / 100);
        var window = profile.End - profile.Start;
        var windowMs = (long)(options.Duration < window ? options.Duration.Value : window).TotalMilliseconds;

        var master = new SplitMix64(unchecked((ulong)(long)options.Seed));
        var random = new SplitMix64[slots.Count];
        var phaseMs = new long[slots.Count];
        var occupied = new bool[slots.Count];
        var lastReport = new DateTimeOffset[slots.Count];
        for (var i = 0; i < slots.Count; i++)
        {
            random[i] = new SplitMix64(master.NextUInt64());
            // Over the whole interval, so the rate is the same at every instant.
            phaseMs[i] = random[i].NextInclusive(intervalMs) - 1;
        }

        // The jitter lets a round's last reports fall into the next one: they wait to be sorted with it.
        var pending = new List<(long At, int Slot, SimulatedEvent Event)>(slots.Count);
        for (long roundStart = 0; roundStart < windowMs; roundStart += intervalMs)
        {
            for (var i = 0; i < slots.Count; i++)
            {
                // Every draw happens on every report, so one outcome never shifts the others.
                var at = roundStart + phaseMs[i] + random[i].NextInclusive(jitterMs) - 1;
                var redraw = random[i].NextInclusive(1000) <= redrawPerMille;
                var draw = random[i].NextInclusive(1000);
                var eventId = random[i].NextGuidV8();
                if (at >= windowMs)
                {
                    continue;
                }

                var occurredAt = profile.Start.AddMilliseconds(at);
                var released = roundStart > 0 && profile.LargeEventEnded(slots[i].Zone, lastReport[i], occurredAt);
                lastReport[i] = occurredAt;
                if (redraw || released || roundStart == 0)
                {
                    occupied[i] = draw <= profile.OccupancyPerMille(slots[i].Zone, occurredAt);
                }

                var type = occupied[i] ? OccupancyStates.Occupied : OccupancyStates.Free;
                pending.Add((at, i, new SimulatedEvent(eventId, slots[i].Slot.SensorId, slots[i].Slot.SlotId, type, occurredAt, options.SensorType)));
            }

            pending.Sort((a, b) => a.At != b.At ? a.At.CompareTo(b.At) : a.Slot.CompareTo(b.Slot));
            // No later round reaches before its own start.
            var complete = pending.FindIndex(report => report.At >= roundStart + intervalMs);
            if (complete < 0)
            {
                complete = pending.Count;
            }

            for (var i = 0; i < complete; i++)
            {
                yield return pending[i].Event;
            }

            pending.RemoveRange(0, complete);
        }

        foreach (var report in pending)
        {
            yield return report.Event;
        }
    }
}
