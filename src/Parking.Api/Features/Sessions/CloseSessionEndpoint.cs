using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Parking.Api.Endpoints;
using Parking.Api.Errors;
using Parking.Api.Security;
using Parking.Application.Sessions;

namespace Parking.Api.Features.Sessions;

internal sealed class CloseSessionEndpoint : IEndpoint
{
    public void Map(IEndpointRouteBuilder endpoints) =>
        endpoints.MapPost("/sessions/{id:guid}/close", HandleAsync)
            .RequireAuthorization(Roles.Driver)
            .WithName("CloseSession")
            .WithSummary("Closes a session, paying it when a payment method is given (RF-02, Q2). 409: sessions.invalid-state, stale-version.");

    private static async Task<Results<Ok<SessionResponse>, ProblemHttpResult>> HandleAsync(
        Guid id, CloseSessionRequest? request, ClaimsPrincipal user, CloseSession closeSession, CancellationToken cancellationToken) =>
        user.ActorId() is { } driverId
            ? SessionResults.Ok(await closeSession.HandleAsync(id, request?.PaymentMethodId, driverId, cancellationToken))
            : Problems.Forbidden();
}
