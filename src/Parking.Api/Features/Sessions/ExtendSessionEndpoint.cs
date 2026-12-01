using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Parking.Api.Endpoints;
using Parking.Api.Errors;
using Parking.Api.Security;
using Parking.Application.Sessions;

namespace Parking.Api.Features.Sessions;

internal sealed class ExtendSessionEndpoint : IEndpoint
{
    public void Map(IEndpointRouteBuilder endpoints) =>
        endpoints.MapPost("/sessions/{id:guid}/extend", HandleAsync)
            .RequireAuthorization(Roles.Driver)
            .WithName("ExtendSession")
            .WithSummary("Moves the planned end of an open session later (RF-02). 409: sessions.invalid-state, sessions.invalid-extension, stale-version.");

    private static async Task<Results<Ok<SessionResponse>, ProblemHttpResult>> HandleAsync(
        Guid id, ExtendSessionRequest request, ClaimsPrincipal user, ExtendSession extendSession, CancellationToken cancellationToken) =>
        user.ActorId() is { } driverId
            ? SessionResults.Ok(await extendSession.HandleAsync(id, request.PlannedEndAt, driverId, cancellationToken))
            : Problems.Forbidden();
}
