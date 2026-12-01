using Microsoft.AspNetCore.Http.HttpResults;
using Parking.Api.Endpoints;
using Parking.Api.Errors;
using Parking.Api.Security;
using Parking.Application.Tariffs;
using Parking.Domain.Tariffs;

namespace Parking.Api.Features.Tariffs;

internal sealed class GetTariffEndpoint : IEndpoint
{
    public void Map(IEndpointRouteBuilder endpoints) =>
        endpoints.MapGet("/tariffs/{id:guid}", HandleAsync)
            .RequireAuthorization(Roles.ParkOperator)
            .WithName("GetTariff")
            .WithSummary("Reads a tariff version (RF-06).");

    private static async Task<Results<Ok<TariffResponse>, ProblemHttpResult>> HandleAsync(
        Guid id, ITariffRepository tariffs, CancellationToken cancellationToken) =>
        await tariffs.GetAsync(id, cancellationToken) is { } tariff
            ? TypedResults.Ok(TariffResponse.From(tariff))
            : Problems.NotFound(nameof(Tariff), id);
}
