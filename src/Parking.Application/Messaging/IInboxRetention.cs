namespace Parking.Application.Messaging;

/// <summary>The inbox's clean-up (F4-LIFE).</summary>
public interface IInboxRetention
{
    /// <summary>
    /// Deletes the rows of up to <paramref name="limit"/> messages whose outbox row is gone and whose
    /// every consumer recorded them from a stream entry older than <paramref name="beforeStreamMs"/>
    /// (a row without a position is never deleted). Returns the rows deleted.
    /// </summary>
    Task<int> DeleteSettledAsync(long beforeStreamMs, int limit, CancellationToken cancellationToken);
}
