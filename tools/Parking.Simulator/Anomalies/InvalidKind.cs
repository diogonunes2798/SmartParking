namespace Parking.Simulator.Anomalies;

/// <summary>The ways an invalid message is broken (A4).</summary>
internal enum InvalidKind
{
    MalformedJson,
    MissingField,
    InvalidType,
    UnknownSlot,
    SensorNotActive,
}
