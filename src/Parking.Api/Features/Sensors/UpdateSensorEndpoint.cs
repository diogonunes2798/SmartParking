using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Parking.Api.Endpoints;
using Parking.Api.Errors;
using Parking.Api.Security;
using Parking.Application.Sensors;

namespace Parking.Api.Features.Sensors;

internal sealed class UpdateSensorEndpoint : IEndpoint
{
    public void Map(IEndpointRouteBuilder endpoints) =>
        endpoints.MapPut("/sensors/{id:guid}", HandleAsync)
            .RequireAuthorization(Roles.ParkOperator)
            .WithName("UpdateSensor")
            .WithSummary("Changes a sensor: slot, model, firmware or status (RF-06).");

    private static async Task<Results<Ok<SensorResponse>, ProblemHttpResult>> HandleAsync(
        Guid id, UpdateSensorRequest request, ClaimsPrincipal user, UpdateSensor updateSensor, CancellationToken cancellationToken)
    {
        var result = await updateSensor.HandleAsync(id, request.ToData(), user.ActorId(), cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(SensorResponse.From(result.Value)) : Problems.From(result.Error!);
    }
}
