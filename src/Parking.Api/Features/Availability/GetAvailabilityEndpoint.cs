using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Parking.Api.Endpoints;
using Parking.Api.Errors;
using Parking.Api.Security;
using Parking.Application.Availability;

namespace Parking.Api.Features.Availability;

/// <summary>
/// RF-03, spec section 8. The state is read directly from the read model: no cache over
/// availability (performance.md). 503 <c>availability.rebuilding</c> while the state is not ready
/// (section 7.3). The read model is only registered in variant H until F6, hence [FromServices].
/// </summary>
internal sealed class GetAvailabilityEndpoint : IEndpoint
{
    public void Map(IEndpointRouteBuilder endpoints) =>
        endpoints.MapGet("/availability", HandleAsync)
            .RequireAuthorization(Roles.Driver)
            .WithName("GetAvailability")
            .WithSummary("Free slots by vehicle type of one park, zone or operator (RF-03); 503 availability.rebuilding while the state is rebuilt.");

    private static async Task<Results<Ok<AvailabilityResponse>, ProblemHttpResult>> HandleAsync(
        [AsParameters] AvailabilityRequest request, [FromServices] IAvailabilityReadModel availability, CancellationToken cancellationToken)
    {
        var snapshot = await availability.GetAsync(request.ToQuery(), cancellationToken);
        return snapshot is null
            ? Problems.ServiceUnavailable(AvailabilityErrors.Rebuilding, "The availability state is being rebuilt; retry shortly.")
            : TypedResults.Ok(AvailabilityResponse.From(snapshot));
    }
}
