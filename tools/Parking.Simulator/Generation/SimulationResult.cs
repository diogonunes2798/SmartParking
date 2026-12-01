namespace Parking.Simulator.Generation;

/// <summary>The deliveries in send order and the expected final state per slot.</summary>
internal sealed record SimulationResult(IReadOnlyList<SimulatedEvent> Deliveries, IReadOnlyDictionary<Guid, ExpectedSlotState> Expected);
