using Parking.Application.Common;
using Parking.Domain.Common;
using Parking.Domain.Parks;

namespace Parking.Application.Parks;

public sealed class UpdatePark(IParkRepository parks, ConfigurationChange change, TimeProvider clock)
{
    public async Task<Result<Park>> HandleAsync(Guid id, ParkData data, Guid? actorId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(data);

        if (await parks.GetForUpdateAsync(id, cancellationToken) is not { } park)
        {
            return Result.Failure<Park>(ApplicationErrors.NotFound(nameof(Park), id));
        }

        park.Update(data.Name, new GeoLocation(data.Latitude, data.Longitude), data.Capacity, data.Type, data.OperatorId, data.ZoneId);

        return await change.CommitAsync(park, "updated", nameof(Park), park.Id, actorId, ParkChanged.From(park, clock.GetUtcNow()), cancellationToken);
    }
}
