using Microsoft.AspNetCore.Http.HttpResults;
using Parking.Api.Endpoints;
using Parking.Api.Security;
using Parking.Application.Parks;

namespace Parking.Api.Features.Parks;

internal sealed class ListParksEndpoint : IEndpoint
{
    public void Map(IEndpointRouteBuilder endpoints) =>
        endpoints.MapGet("/parks", HandleAsync)
            .RequireAuthorization(Roles.ParkOperator)
            .WithName("ListParks")
            .WithSummary("Lists the parks, by name (RF-06).");

    private static async Task<Ok<List<ParkResponse>>> HandleAsync(IParkRepository parks, CancellationToken cancellationToken) =>
        TypedResults.Ok((await parks.ListAsync(cancellationToken)).Select(ParkResponse.From).ToList());
}
