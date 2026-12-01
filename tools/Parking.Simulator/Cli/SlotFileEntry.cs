namespace Parking.Simulator.Cli;

/// <summary>One entry of the slots file: <c>[{ "slotId": "…", "sensorId": "…" }]</c>.</summary>
internal sealed record SlotFileEntry
{
    public required Guid SlotId { get; init; }

    public required Guid SensorId { get; init; }
}
