namespace Parking.Application.Ingestion;

public interface IRejectedEventStore
{
    /// <summary>
    /// Records a rejection. Returns false when the store does not take it; the caller still
    /// rejects the event (F3-D2).
    /// </summary>
    Task<bool> TryRecordAsync(RejectedEvent rejected, CancellationToken cancellationToken);
}
