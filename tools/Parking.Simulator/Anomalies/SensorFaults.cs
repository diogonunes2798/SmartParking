using Parking.Simulator.Generation;

namespace Parking.Simulator.Anomalies;

/// <summary>
/// Applies faulty sensors to a stream of events (report section 7.1.3; F5-6A). A wrong clock moves
/// <c>occurredAt</c> by a constant per sensor and keeps the send order, so a slot's events stay in
/// order and the expected state follows the stamped instants; the skew must stay inside the API's
/// tolerance of 5 minutes. A silent sensor's events are removed.
/// </summary>
internal static class SensorFaults
{
    private static readonly TimeSpan LargestSkew = TimeSpan.FromMinutes(4);

    public static IReadOnlyList<SimulatedEvent> Apply(IReadOnlyList<SimulatedEvent> events, SensorFaultOptions options)
    {
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentOutOfRangeException.ThrowIfNegative(options.SkewedSensors);
        ArgumentOutOfRangeException.ThrowIfNegative(options.SilentSensors);
        ArgumentOutOfRangeException.ThrowIfLessThan(options.MaxSkew, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(options.MaxSkew, LargestSkew);

        // In order of first appearance, so the choice does not depend on the ids.
        Guid[] sensors = [.. events.Select(e => e.SensorId).Distinct()];
        ArgumentOutOfRangeException.ThrowIfGreaterThan(options.SkewedSensors, sensors.Length);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(options.SilentSensors, sensors.Length);

        var random = new SplitMix64(unchecked((ulong)(long)options.Seed) ^ 0xFA_017UL);
        var maxSkewMs = (long)options.MaxSkew.TotalMilliseconds;
        var offsets = Choose(sensors, options.SkewedSensors, random).ToDictionary(sensor => sensor, _ => Skew(maxSkewMs, random));
        var silent = Choose(sensors, options.SilentSensors, random).ToHashSet();
        var until = options.SilentFrom + options.SilentFor;

        return
        [
            .. events
                .Where(e => !(silent.Contains(e.SensorId) && e.OccurredAt >= options.SilentFrom && e.OccurredAt < until))
                .Select(e => offsets.TryGetValue(e.SensorId, out var offset) ? e with { OccurredAt = e.OccurredAt + offset } : e),
        ];
    }

    private static Guid[] Choose(Guid[] sensors, int wanted, SplitMix64 random)
    {
        var items = (Guid[])sensors.Clone();
        for (var i = 0; i < wanted; i++)
        {
            var other = i + (int)random.NextInclusive(items.Length - i) - 1;
            (items[i], items[other]) = (items[other], items[i]);
        }

        return items[..wanted];
    }

    /// <summary>Never zero, ahead or behind.</summary>
    private static TimeSpan Skew(long maxMs, SplitMix64 random)
    {
        if (maxMs == 0)
        {
            return TimeSpan.Zero;
        }

        var size = random.NextInclusive(maxMs);
        return TimeSpan.FromMilliseconds(random.NextInclusive(2) == 1 ? size : -size);
    }
}
