using Microsoft.AspNetCore.Http.HttpResults;
using Parking.Api.Endpoints;
using Parking.Api.Errors;
using Parking.Api.Security;
using Parking.Application.Parks;
using Parking.Domain.Parks;

namespace Parking.Api.Features.Parks;

internal sealed class GetParkEndpoint : IEndpoint
{
    public void Map(IEndpointRouteBuilder endpoints) =>
        endpoints.MapGet("/parks/{id:guid}", HandleAsync)
            .RequireAuthorization(Roles.ParkOperator)
            .WithName("GetPark")
            .WithSummary("Reads a park (RF-06).");

    private static async Task<Results<Ok<ParkResponse>, ProblemHttpResult>> HandleAsync(
        Guid id, IParkRepository parks, CancellationToken cancellationToken) =>
        await parks.GetAsync(id, cancellationToken) is { } park
            ? TypedResults.Ok(ParkResponse.From(park))
            : Problems.NotFound(nameof(Park), id);
}
