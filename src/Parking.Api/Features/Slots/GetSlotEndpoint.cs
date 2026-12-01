using Microsoft.AspNetCore.Http.HttpResults;
using Parking.Api.Endpoints;
using Parking.Api.Errors;
using Parking.Api.Security;
using Parking.Application.Slots;
using Parking.Domain.Slots;

namespace Parking.Api.Features.Slots;

internal sealed class GetSlotEndpoint : IEndpoint
{
    public void Map(IEndpointRouteBuilder endpoints) =>
        endpoints.MapGet("/slots/{id:guid}", HandleAsync)
            .RequireAuthorization(Roles.ParkOperator)
            .WithName("GetSlot")
            .WithSummary("Reads a slot (RF-06).");

    private static async Task<Results<Ok<SlotResponse>, ProblemHttpResult>> HandleAsync(
        Guid id, ISlotRepository slots, CancellationToken cancellationToken) =>
        await slots.GetAsync(id, cancellationToken) is { } slot
            ? TypedResults.Ok(SlotResponse.From(slot))
            : Problems.NotFound(nameof(ParkingSlot), id);
}
