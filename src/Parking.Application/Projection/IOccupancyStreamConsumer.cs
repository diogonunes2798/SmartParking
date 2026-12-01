namespace Parking.Application.Projection;

/// <summary>
/// The consumer side of the occupancy stream for one consumer of the projectors' group. A lost
/// group is recreated by the implementation (F3-PROJ); the caller only reads and acknowledges.
/// </summary>
public interface IOccupancyStreamConsumer
{
    /// <summary>This consumer's delivered but unacknowledged messages (after a restart or a failed pass).</summary>
    Task<OccupancyBatch> ReadOwnPendingAsync(int count, CancellationToken cancellationToken);

    /// <summary>Messages of other consumers idle for longer than the configured threshold, now this consumer's.</summary>
    Task<OccupancyBatch> ClaimIdleAsync(int count, CancellationToken cancellationToken);

    Task<OccupancyBatch> ReadNewAsync(int count, CancellationToken cancellationToken);

    Task AcknowledgeAsync(IReadOnlyCollection<string> messageIds, CancellationToken cancellationToken);
}
