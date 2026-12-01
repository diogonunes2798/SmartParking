using Microsoft.AspNetCore.Http.HttpResults;
using Parking.Api.Endpoints;
using Parking.Api.Security;
using Parking.Application.Sensors;

namespace Parking.Api.Features.Sensors;

internal sealed class ListSensorsEndpoint : IEndpoint
{
    public void Map(IEndpointRouteBuilder endpoints) =>
        endpoints.MapGet("/sensors", HandleAsync)
            .RequireAuthorization(Roles.ParkOperator)
            .WithName("ListSensors")
            .WithSummary("Lists the sensors of a slot, active and inactive (RF-06). slotId is required.");

    private static async Task<Ok<List<SensorResponse>>> HandleAsync(
        [AsParameters] ListSensorsQuery query, ISensorRepository sensors, CancellationToken cancellationToken) =>
        TypedResults.Ok((await sensors.ListBySlotAsync(query.SlotId!.Value, cancellationToken)).Select(SensorResponse.From).ToList());
}
