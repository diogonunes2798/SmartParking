namespace Parking.Application.Ingestion;

public enum AppendOutcome
{
    /// <summary>Stored and confirmed by the store's durability guarantee.</summary>
    Accepted,
}
