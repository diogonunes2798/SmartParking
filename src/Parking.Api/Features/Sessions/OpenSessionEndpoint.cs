using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Parking.Api.Endpoints;
using Parking.Api.Errors;
using Parking.Api.Security;
using Parking.Application.Sessions;

namespace Parking.Api.Features.Sessions;

internal sealed class OpenSessionEndpoint : IEndpoint
{
    public void Map(IEndpointRouteBuilder endpoints) =>
        endpoints.MapPost("/sessions", HandleAsync)
            .RequireAuthorization(Roles.Driver)
            .WithName("OpenSession")
            .WithSummary("Opens a parking session with the zone's current tariff (RF-02). 409: sessions.slot-already-occupied, sessions.vehicle-already-parked, sessions.no-tariff.");

    private static async Task<Results<Created<SessionResponse>, ProblemHttpResult>> HandleAsync(
        OpenSessionRequest request, ClaimsPrincipal user, OpenSession openSession, CancellationToken cancellationToken)
    {
        if (user.ActorId() is not { } driverId)
        {
            return Problems.Forbidden();
        }

        var result = await openSession.HandleAsync(request.SlotId, request.VehicleId, request.PlannedEndAt, driverId, cancellationToken);
        return result.IsSuccess
            ? TypedResults.Created($"{EndpointComposition.ApiPrefix}/sessions/{result.Value.Id}", SessionResponse.From(result.Value))
            : Problems.From(result.Error!);
    }
}
