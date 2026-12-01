using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Parking.Api.Endpoints;
using Parking.Api.Errors;
using Parking.Api.Security;
using Parking.Application.Sessions;
using Parking.Domain.Sessions;

namespace Parking.Api.Features.Sessions;

internal sealed class GetSessionEndpoint : IEndpoint
{
    public void Map(IEndpointRouteBuilder endpoints) =>
        endpoints.MapGet("/sessions/{id:guid}", HandleAsync)
            .RequireAuthorization(Roles.Driver)
            .WithName("GetSession")
            .WithSummary("Reads one of the caller's sessions (RF-02); another driver's session is 404.");

    private static async Task<Results<Ok<SessionResponse>, ProblemHttpResult>> HandleAsync(
        Guid id, ClaimsPrincipal user, ISessionRepository sessions, CancellationToken cancellationToken)
    {
        if (user.ActorId() is not { } driverId)
        {
            return Problems.Forbidden();
        }

        return await sessions.GetAsync(id, cancellationToken) is { } session && session.UserId == driverId
            ? TypedResults.Ok(SessionResponse.From(session))
            : Problems.NotFound(nameof(ParkingSession), id);
    }
}
