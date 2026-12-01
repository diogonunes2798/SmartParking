using Microsoft.AspNetCore.Http.HttpResults;
using Parking.Api.Endpoints;
using Parking.Api.Errors;
using Parking.Api.Security;
using Parking.Application.Sensors;
using Parking.Domain.Sensors;

namespace Parking.Api.Features.Sensors;

internal sealed class GetSensorEndpoint : IEndpoint
{
    public void Map(IEndpointRouteBuilder endpoints) =>
        endpoints.MapGet("/sensors/{id:guid}", HandleAsync)
            .RequireAuthorization(Roles.ParkOperator)
            .WithName("GetSensor")
            .WithSummary("Reads a sensor (RF-06).");

    private static async Task<Results<Ok<SensorResponse>, ProblemHttpResult>> HandleAsync(
        Guid id, ISensorRepository sensors, CancellationToken cancellationToken) =>
        await sensors.GetAsync(id, cancellationToken) is { } sensor
            ? TypedResults.Ok(SensorResponse.From(sensor))
            : Problems.NotFound(nameof(Sensor), id);
}
