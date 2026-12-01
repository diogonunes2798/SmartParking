using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Parking.Api.Endpoints;
using Parking.Api.Errors;
using Parking.Api.Security;
using Parking.Application.Tariffs;

namespace Parking.Api.Features.Tariffs;

internal sealed class CreateTariffEndpoint : IEndpoint
{
    public void Map(IEndpointRouteBuilder endpoints) =>
        endpoints.MapPost("/tariffs", HandleAsync)
            .RequireAuthorization(Roles.ParkOperator)
            .WithName("CreateTariff")
            .WithSummary("Creates a tariff version of a zone (RF-06). Overlapping versions answer 409 tariffs.overlap.");

    private static async Task<Results<Created<TariffResponse>, ProblemHttpResult>> HandleAsync(
        CreateTariffRequest request, ClaimsPrincipal user, CreateTariff createTariff, CancellationToken cancellationToken)
    {
        var result = await createTariff.HandleAsync(request.ToData(), user.ActorId(), cancellationToken);
        return result.IsSuccess
            ? TypedResults.Created($"{EndpointComposition.ApiPrefix}/tariffs/{result.Value.Id}", TariffResponse.From(result.Value))
            : Problems.From(result.Error!);
    }
}
