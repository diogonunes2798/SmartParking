namespace Parking.Application.Ingestion;

public enum AppendOutcome
{
    /// <summary>Stored and confirmed by the store's durability guarantee.</summary>
    Accepted,

    /// <summary>The eventId was already accepted; nothing was stored or published (Q8).</summary>
    Duplicate,

    /// <summary>The store did not confirm the write; the sender should retry (never 202).</summary>
    Unavailable,
}
