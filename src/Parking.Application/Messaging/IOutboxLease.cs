namespace Parking.Application.Messaging;

/// <summary>
/// A batch of unpublished messages locked for this publisher until <see cref="CommitAsync"/>
/// (or rolled back on dispose). Other publishers skip the locked rows.
/// </summary>
public interface IOutboxLease : IAsyncDisposable
{
    IReadOnlyList<OutboxEnvelope> Messages { get; }

    /// <summary>Records that the stream accepted the message; applied at commit.</summary>
    void MarkPublished(Guid id, DateTimeOffset publishedAt);

    /// <summary>Records a failed attempt (attempts + 1); applied at commit.</summary>
    void MarkFailed(Guid id);

    Task CommitAsync(CancellationToken cancellationToken);
}
