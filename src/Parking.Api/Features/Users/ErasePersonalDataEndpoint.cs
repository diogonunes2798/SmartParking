using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Parking.Api.Endpoints;
using Parking.Api.Errors;
using Parking.Api.Security;
using Parking.Application.Users;

namespace Parking.Api.Features.Users;

/// <summary>RNF-06, spec sections 8 and 9 (F4-SEC): 204 once the user's personal data is gone, 404 for an unknown user.</summary>
internal sealed class ErasePersonalDataEndpoint : IEndpoint
{
    public void Map(IEndpointRouteBuilder endpoints) =>
        endpoints.MapDelete("/users/{id:guid}/personal-data", HandleAsync)
            .RequireAuthorization(Roles.Admin)
            .WithName("ErasePersonalData")
            .WithSummary("Erases a user's name, e-mail and plates, keeping the financial records (RNF-06). A concurrent change to the user answers 409 stale-version.");

    private static async Task<Results<NoContent, ProblemHttpResult>> HandleAsync(
        Guid id, ClaimsPrincipal user, ErasePersonalData erase, CancellationToken cancellationToken)
    {
        var result = await erase.HandleAsync(id, user.ActorId(), cancellationToken);
        return result.IsSuccess ? TypedResults.NoContent() : Problems.From(result.Error!);
    }
}
