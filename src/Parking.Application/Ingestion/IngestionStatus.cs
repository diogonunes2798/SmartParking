namespace Parking.Application.Ingestion;

public enum IngestionStatus
{
    Accepted,
    Duplicate,
    UnknownSlot,
    SensorNotActive,
    Unavailable,
}
