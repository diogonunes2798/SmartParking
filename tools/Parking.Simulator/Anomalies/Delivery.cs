using Parking.Simulator.Generation;

namespace Parking.Simulator.Anomalies;

/// <summary>
/// One request of a run, in send order. For an invalid message, <paramref name="Event"/> is the
/// event it was made from, with an id of its own.
/// </summary>
internal sealed record Delivery(DeliveryKind Kind, SimulatedEvent Event, InvalidKind? Invalid);
