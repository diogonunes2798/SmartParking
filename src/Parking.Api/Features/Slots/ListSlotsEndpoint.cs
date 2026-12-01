using Microsoft.AspNetCore.Http.HttpResults;
using Parking.Api.Endpoints;
using Parking.Api.Security;
using Parking.Application.Slots;

namespace Parking.Api.Features.Slots;

internal sealed class ListSlotsEndpoint : IEndpoint
{
    public void Map(IEndpointRouteBuilder endpoints) =>
        endpoints.MapGet("/slots", HandleAsync)
            .RequireAuthorization(Roles.ParkOperator)
            .WithName("ListSlots")
            .WithSummary("Lists the slots of a park, by code (RF-06). parkId is required.");

    private static async Task<Ok<List<SlotResponse>>> HandleAsync(
        [AsParameters] ListSlotsQuery query, ISlotRepository slots, CancellationToken cancellationToken) =>
        TypedResults.Ok((await slots.ListByParkAsync(query.ParkId!.Value, cancellationToken)).Select(SlotResponse.From).ToList());
}
