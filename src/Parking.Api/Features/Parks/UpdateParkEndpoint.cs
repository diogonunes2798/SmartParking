using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Parking.Api.Endpoints;
using Parking.Api.Errors;
using Parking.Api.Security;
using Parking.Application.Parks;

namespace Parking.Api.Features.Parks;

internal sealed class UpdateParkEndpoint : IEndpoint
{
    public void Map(IEndpointRouteBuilder endpoints) =>
        endpoints.MapPut("/parks/{id:guid}", HandleAsync)
            .RequireAuthorization(Roles.ParkOperator)
            .WithName("UpdatePark")
            .WithSummary("Replaces a park's attributes (RF-06). A concurrent change answers 409 stale-version.");

    private static async Task<Results<Ok<ParkResponse>, ProblemHttpResult>> HandleAsync(
        Guid id, ParkRequest request, ClaimsPrincipal user, UpdatePark updatePark, CancellationToken cancellationToken)
    {
        var result = await updatePark.HandleAsync(id, request.ToData(), user.ActorId(), cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(ParkResponse.From(result.Value)) : Problems.From(result.Error!);
    }
}
