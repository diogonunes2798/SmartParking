using Parking.Simulator.Generation;
using Parking.Simulator.Profiles;

namespace Parking.Simulator.Anomalies;

/// <summary>The events of a run: the slots' reports and, from an instant on, those of sensors of a new type.</summary>
internal static class LoadStream
{
    public const string NewSensorType = "multi-v2";

    public static IReadOnlyList<SimulatedEvent> WithNewSensors(
        IReadOnlyList<SimulatedEvent> events,
        DemandProfile profile,
        IReadOnlyList<ProfiledSlot> added,
        ReportOptions options,
        DateTimeOffset from)
    {
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(options);

        // Another seed, so the new sensors do not repeat the draws of the first slots.
        var fresh = ProfiledHistory
            .Events(profile, added, options with { Seed = options.Seed ^ 0x4E57, SensorType = NewSensorType })
            .Where(simulated => simulated.OccurredAt >= from);

        // A stable sort: events of one instant keep their order.
        return [.. events.Concat(fresh).OrderBy(simulated => simulated.OccurredAt)];
    }
}
