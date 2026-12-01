using Microsoft.AspNetCore.Http.HttpResults;
using Parking.Api.Endpoints;
using Parking.Api.Security;
using Parking.Application.Tariffs;

namespace Parking.Api.Features.Tariffs;

internal sealed class ListTariffsEndpoint : IEndpoint
{
    public void Map(IEndpointRouteBuilder endpoints) =>
        endpoints.MapGet("/tariffs", HandleAsync)
            .RequireAuthorization(Roles.ParkOperator)
            .WithName("ListTariffs")
            .WithSummary("Lists the tariff versions of a zone, by start of validity (RF-06). zoneId is required.");

    private static async Task<Ok<List<TariffResponse>>> HandleAsync(
        [AsParameters] ListTariffsQuery query, ITariffRepository tariffs, CancellationToken cancellationToken) =>
        TypedResults.Ok((await tariffs.ListByZoneAsync(query.ZoneId!.Value, cancellationToken)).Select(TariffResponse.From).ToList());
}
