using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Parking.Api.Endpoints;
using Parking.Api.Errors;
using Parking.Api.Security;
using Parking.Application.Availability;

namespace Parking.Api.Features.Parks;

/// <summary>
/// RF-04, spec section 8 (F4-NEARBY): the parks within a radius, by distance or by free slots. 503
/// <c>availability.rebuilding</c> while the state is not ready (F4-D7). The port is only registered
/// in variant H until F6, hence [FromServices].
/// </summary>
internal sealed class GetNearbyParksEndpoint : IEndpoint
{
    public void Map(IEndpointRouteBuilder endpoints) =>
        endpoints.MapGet("/parks/nearby", HandleAsync)
            .RequireAuthorization(Roles.Driver)
            .WithName("GetNearbyParks")
            .WithSummary("Parks within radiusM of a position, by distance or by free slots (RF-04); 503 availability.rebuilding while the state is rebuilt.");

    private static async Task<Results<Ok<NearbyParksResponse>, ProblemHttpResult>> HandleAsync(
        [AsParameters] NearbyParksRequest request, [FromServices] INearbyParks nearby, CancellationToken cancellationToken)
    {
        // The validator requires the three values.
        var parks = await nearby.FindAsync(request.Lat!.Value, request.Lon!.Value, request.RadiusM!.Value, cancellationToken);
        return parks is null
            ? Problems.ServiceUnavailable(AvailabilityErrors.Rebuilding, "The availability state is being rebuilt; retry shortly.")
            : TypedResults.Ok(NearbyParksResponse.From(NearbyOrder.Sort(parks, request.ToSort())));
    }
}
