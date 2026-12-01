using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Parking.Api.Endpoints;
using Parking.Api.Errors;
using Parking.Api.Security;
using Parking.Application.Slots;

namespace Parking.Api.Features.Slots;

internal sealed class CreateSlotEndpoint : IEndpoint
{
    public void Map(IEndpointRouteBuilder endpoints) =>
        endpoints.MapPost("/slots", HandleAsync)
            .RequireAuthorization(Roles.ParkOperator)
            .WithName("CreateSlot")
            .WithSummary("Creates a slot in a park (RF-06). The code is unique per park: 409 slots.duplicate-code.");

    private static async Task<Results<Created<SlotResponse>, ProblemHttpResult>> HandleAsync(
        CreateSlotRequest request, ClaimsPrincipal user, CreateSlot createSlot, CancellationToken cancellationToken)
    {
        var result = await createSlot.HandleAsync(request.ToData(), user.ActorId(), cancellationToken);
        return result.IsSuccess
            ? TypedResults.Created($"{EndpointComposition.ApiPrefix}/slots/{result.Value.Id}", SlotResponse.From(result.Value))
            : Problems.From(result.Error!);
    }
}
