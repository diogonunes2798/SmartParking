using Parking.Application.Ingestion;
using Parking.Application.Republishing;

namespace Parking.Infrastructure.Redis.Ingestion;

/// <summary>
/// Variant H, spec section 7.1 step 3: after the inner store accepts an event (MongoDB first),
/// hands it to stream:occupancy. Only accepted events are published; a duplicate is not (Q8).
/// A publish that fails or times out does not undo the acceptance: the event keeps
/// <c>pending</c> and the republisher sends it (failure case 6).
/// </summary>
internal sealed class StreamPublishingOccupancyEventStore(IOccupancyEventStore inner, IOccupancyStreamPublisher publisher) : IOccupancyEventStore
{
    public async Task<AppendOutcome> AppendAsync(OccupancyEvent occupancyEvent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(occupancyEvent);

        var outcome = await inner.AppendAsync(occupancyEvent, cancellationToken);
        if (outcome == AppendOutcome.Accepted)
        {
            await publisher.TryPublishAsync(occupancyEvent, cancellationToken);
        }

        return outcome;
    }
}
