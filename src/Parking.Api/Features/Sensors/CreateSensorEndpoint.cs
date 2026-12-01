using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Parking.Api.Endpoints;
using Parking.Api.Errors;
using Parking.Api.Security;
using Parking.Application.Sensors;

namespace Parking.Api.Features.Sensors;

internal sealed class CreateSensorEndpoint : IEndpoint
{
    public void Map(IEndpointRouteBuilder endpoints) =>
        endpoints.MapPost("/sensors", HandleAsync)
            .RequireAuthorization(Roles.ParkOperator)
            .WithName("CreateSensor")
            .WithSummary("Installs an active sensor on a slot (RF-06). One active sensor per slot: 409 sensors.slot-has-active-sensor.");

    private static async Task<Results<Created<SensorResponse>, ProblemHttpResult>> HandleAsync(
        CreateSensorRequest request, ClaimsPrincipal user, CreateSensor createSensor, CancellationToken cancellationToken)
    {
        var result = await createSensor.HandleAsync(request.SlotId, request.Model, request.Firmware, user.ActorId(), cancellationToken);
        return result.IsSuccess
            ? TypedResults.Created($"{EndpointComposition.ApiPrefix}/sensors/{result.Value.Id}", SensorResponse.From(result.Value))
            : Problems.From(result.Error!);
    }
}
