namespace Parking.Application.Ingestion;

/// <summary>
/// Spec section 7.1, steps 1 and 2: enrich a validated event from the configuration map, or
/// reject it into rejected_events; store an accepted event. Shape validation happens at the
/// HTTP edge, which calls <see cref="RejectAsync"/> for its own failures.
/// </summary>
public sealed class IngestOccupancyEvent(IngestionTopology topology, IOccupancyEventStore events, IRejectedEventStore rejections)
{
    public async Task<IngestionStatus> HandleAsync(OccupancyEventInput input, RawSubmission raw, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(raw);

        var (resolution, placement) = await topology.ResolveAsync(input.SlotId, input.SensorId, cancellationToken);
        switch (resolution)
        {
            case TopologyResolution.UnknownSlot:
                await RejectAsync(raw, IngestionErrors.UnknownSlot, Error("slotId", "The slot is unknown."), cancellationToken);
                return IngestionStatus.UnknownSlot;
            case TopologyResolution.SensorNotActive:
                await RejectAsync(raw, IngestionErrors.SensorNotActive, Error("sensorId", "The sensor is not the active sensor of the slot."), cancellationToken);
                return IngestionStatus.SensorNotActive;
            case TopologyResolution.Unavailable:
                return IngestionStatus.Unavailable;
        }

        var occupancyEvent = new OccupancyEvent(
            input.EventId,
            input.SensorId,
            input.SlotId,
            placement!.ParkId,
            placement.ZoneId,
            input.Type,
            input.OccurredAt,
            raw.ReceivedAt,
            input.SensorType,
            input.MetadataJson);

        return await events.AppendAsync(occupancyEvent, cancellationToken) switch
        {
            AppendOutcome.Accepted => IngestionStatus.Accepted,
            AppendOutcome.Duplicate => IngestionStatus.Duplicate,
            AppendOutcome.Unavailable => IngestionStatus.Unavailable,
            var other => throw new InvalidOperationException($"Unexpected append outcome {other}."),
        };
    }

    /// <summary>Records a rejection; a store failure does not change the answer (F3-D2).</summary>
    public Task RejectAsync(RawSubmission raw, string code, IReadOnlyDictionary<string, string[]> errors, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(raw);

        var rejected = new RejectedEvent(Guid.CreateVersion7(), raw.ReceivedAt, code, errors, raw.Body, raw.Length, raw.Truncated);
        return rejections.TryRecordAsync(rejected, cancellationToken);
    }

    private static Dictionary<string, string[]> Error(string field, string message) =>
        new(StringComparer.Ordinal) { [field] = [message] };
}
