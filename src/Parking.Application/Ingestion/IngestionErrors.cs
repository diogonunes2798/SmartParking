namespace Parking.Application.Ingestion;

/// <summary>Stable codes of the ingestion endpoint (spec section 8, decision F3-D1).</summary>
public static class IngestionErrors
{
    public const string UnknownSlot = "ingestion.unknown-slot";
    public const string SensorNotActive = "ingestion.sensor-not-active";
    public const string Unavailable = "ingestion.unavailable";
}
