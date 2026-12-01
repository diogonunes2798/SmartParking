using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Parking.Api.Endpoints;
using Parking.Api.Errors;
using Parking.Api.Security;
using Parking.Application.Slots;

namespace Parking.Api.Features.Slots;

internal sealed class UpdateSlotEndpoint : IEndpoint
{
    public void Map(IEndpointRouteBuilder endpoints) =>
        endpoints.MapPut("/slots/{id:guid}", HandleAsync)
            .RequireAuthorization(Roles.ParkOperator)
            .WithName("UpdateSlot")
            .WithSummary("Changes a slot: park, code, vehicle type or active flag (RF-06).");

    private static async Task<Results<Ok<SlotResponse>, ProblemHttpResult>> HandleAsync(
        Guid id, UpdateSlotRequest request, ClaimsPrincipal user, UpdateSlot updateSlot, CancellationToken cancellationToken)
    {
        var result = await updateSlot.HandleAsync(id, request.ToData(), user.ActorId(), cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(SlotResponse.From(result.Value)) : Problems.From(result.Error!);
    }
}
