using Parking.Application.Availability;
using Parking.Domain.Common;

namespace Parking.Api.Features.Availability;

/// <summary>
/// Query of GET /availability (spec section 8): exactly one of <c>parkId</c>, <c>zoneId</c> and
/// <c>operatorId</c> (the counters exist per park and per zone, and an operator's are the sum of its
/// parks), and an optional <c>vehicleType</c>.
/// </summary>
internal sealed record AvailabilityRequest(Guid? ParkId, Guid? ZoneId, Guid? OperatorId, VehicleType? VehicleType)
{
    public int ScopeCount => new[] { ParkId, ZoneId, OperatorId }.Count(id => id is not null);

    /// <summary>The query for the one scope given; call it only after validation.</summary>
    public AvailabilityQuery ToQuery() =>
        (ParkId, ZoneId, OperatorId) switch
        {
            ({ } park, _, _) => new AvailabilityQuery(AvailabilityScope.Park, park, VehicleType),
            (_, { } zone, _) => new AvailabilityQuery(AvailabilityScope.Zone, zone, VehicleType),
            (_, _, { } operatorId) => new AvailabilityQuery(AvailabilityScope.Operator, operatorId, VehicleType),
            _ => throw new InvalidOperationException("The request names no park, zone or operator."),
        };
}
