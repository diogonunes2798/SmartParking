namespace Parking.Application.Projection;

/// <summary>
/// A well-formed entry of the occupancy stream: the event, its instants in Unix milliseconds
/// and, when tracing was on, the producer's traceparent (F3-STREAM).
/// </summary>
public sealed record OccupancyStreamMessage(
    string MessageId, Guid EventId, Guid SlotId, string Type, long OccurredAtMs, long ReceivedAtMs, string? Traceparent);
