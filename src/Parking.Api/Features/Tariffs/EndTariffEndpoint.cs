using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Parking.Api.Endpoints;
using Parking.Api.Errors;
using Parking.Api.Security;
using Parking.Application.Tariffs;

namespace Parking.Api.Features.Tariffs;

internal sealed class EndTariffEndpoint : IEndpoint
{
    public void Map(IEndpointRouteBuilder endpoints) =>
        endpoints.MapPut("/tariffs/{id:guid}", HandleAsync)
            .RequireAuthorization(Roles.ParkOperator)
            .WithName("EndTariff")
            .WithSummary("Sets or brings forward the end of a tariff version (RF-06, F2-TAR); a later end answers 409 tariffs.invalid-validity.");

    private static async Task<Results<Ok<TariffResponse>, ProblemHttpResult>> HandleAsync(
        Guid id, EndTariffRequest request, ClaimsPrincipal user, EndTariff endTariff, CancellationToken cancellationToken)
    {
        var result = await endTariff.HandleAsync(id, request.ValidTo, user.ActorId(), cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(TariffResponse.From(result.Value)) : Problems.From(result.Error!);
    }
}
