namespace Parking.Simulator.Generation;

/// <summary>One delivery of an occupancy event, in the API body format (spec section 8).</summary>
internal sealed record SimulatedEvent(Guid EventId, Guid SensorId, Guid SlotId, string Type, DateTimeOffset OccurredAt, string SensorType);
