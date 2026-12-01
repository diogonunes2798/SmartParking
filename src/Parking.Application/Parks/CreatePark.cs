using Parking.Application.Common;
using Parking.Domain.Common;
using Parking.Domain.Parks;

namespace Parking.Application.Parks;

public sealed class CreatePark(IParkRepository parks, ConfigurationChange change, TimeProvider clock)
{
    public Task<Result<Park>> HandleAsync(ParkData data, Guid? actorId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(data);

        var park = Park.Create(data.Name, new GeoLocation(data.Latitude, data.Longitude), data.Capacity, data.Type, data.OperatorId, data.ZoneId);
        parks.Add(park);

        return change.CommitAsync(park, "created", nameof(Park), park.Id, actorId, ParkChanged.From(park, clock.GetUtcNow()), cancellationToken);
    }
}
