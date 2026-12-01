using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Parking.Api.Endpoints;
using Parking.Api.Errors;
using Parking.Api.Security;
using Parking.Application.Sessions;

namespace Parking.Api.Features.Sessions;

internal sealed class PaySessionEndpoint : IEndpoint
{
    public void Map(IEndpointRouteBuilder endpoints) =>
        endpoints.MapPost("/sessions/{id:guid}/payment", HandleAsync)
            .RequireAuthorization(Roles.Driver)
            .WithName("PaySession")
            .WithSummary("Pays a closed session (RF-02, Q2). 409: sessions.invalid-state, stale-version.");

    private static async Task<Results<Ok<SessionResponse>, ProblemHttpResult>> HandleAsync(
        Guid id, PaySessionRequest request, ClaimsPrincipal user, PaySession paySession, CancellationToken cancellationToken) =>
        user.ActorId() is { } driverId
            ? SessionResults.Ok(await paySession.HandleAsync(id, request.PaymentMethodId, driverId, cancellationToken))
            : Problems.Forbidden();
}
