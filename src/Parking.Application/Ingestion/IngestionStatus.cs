namespace Parking.Application.Ingestion;

public enum IngestionStatus
{
    Accepted,
    UnknownSlot,
    SensorNotActive,
    Unavailable,
}
