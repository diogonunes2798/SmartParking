using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Parking.Api.Endpoints;
using Parking.Api.Errors;
using Parking.Api.Security;
using Parking.Application.Parks;

namespace Parking.Api.Features.Parks;

internal sealed class CreateParkEndpoint : IEndpoint
{
    public void Map(IEndpointRouteBuilder endpoints) =>
        endpoints.MapPost("/parks", HandleAsync)
            .RequireAuthorization(Roles.ParkOperator)
            .WithName("CreatePark")
            .WithSummary("Creates a park (RF-06).");

    private static async Task<Results<Created<ParkResponse>, ProblemHttpResult>> HandleAsync(
        ParkRequest request, ClaimsPrincipal user, CreatePark createPark, CancellationToken cancellationToken)
    {
        var result = await createPark.HandleAsync(request.ToData(), user.ActorId(), cancellationToken);
        return result.IsSuccess
            ? TypedResults.Created($"{EndpointComposition.ApiPrefix}/parks/{result.Value.Id}", ParkResponse.From(result.Value))
            : Problems.From(result.Error!);
    }
}
