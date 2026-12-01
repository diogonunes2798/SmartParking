namespace Parking.Application.Messaging;

/// <summary>The outbox as the reconciler reads and cleans it (spec section 7.2, step 4).</summary>
public interface IOutboxReconciliationStore
{
    /// <summary>
    /// Messages published before <paramref name="publishedBefore"/> that lack an inbox row for any
    /// of <paramref name="consumers"/>, ordered by (<c>published_at</c>, id) and after
    /// <paramref name="after"/> in that order (keyset paging, so messages that share an instant are not skipped).
    /// </summary>
    Task<IReadOnlyList<PublishedOutboxMessage>> ListUndeliveredAsync(
        DateTimeOffset publishedBefore,
        (DateTimeOffset PublishedAt, Guid Id)? after,
        IReadOnlyCollection<string> consumers,
        int limit,
        CancellationToken cancellationToken);

    /// <summary>Deletes up to <paramref name="limit"/> published messages that every consumer recorded; returns how many.</summary>
    Task<int> DeleteDeliveredAsync(IReadOnlyCollection<string> consumers, int limit, CancellationToken cancellationToken);
}
