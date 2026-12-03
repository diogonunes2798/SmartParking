namespace Parking.Simulator.Anomalies;

/// <summary>What a delivery is: an event on time, an event out of order, a repetition or a message to be rejected.</summary>
internal enum DeliveryKind
{
    Valid,
    Late,
    Duplicate,
    Invalid,
}
