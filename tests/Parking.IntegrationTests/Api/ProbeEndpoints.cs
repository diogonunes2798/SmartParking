using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Parking.Api.Endpoints;
using Parking.Api.Security;

namespace Parking.IntegrationTests.Api;

/// <summary>
/// Test-only endpoints, mapped under /api/v1 by the real composition, so the
/// authentication, authorization and error pipeline is exercised without inventing
/// API surface.
/// </summary>
internal sealed class ProbeEndpoints : IEndpoint
{
    public const string Authenticated = "/api/v1/probe/authenticated";
    public const string Throws = "/api/v1/probe/throws";

    public static string ForRole(string role) => $"/api/v1/probe/roles/{role}";

    public void Map(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/probe/authenticated", Ok).RequireAuthorization();

        foreach (var role in Roles.All)
        {
            endpoints.MapGet($"/probe/roles/{role}", Ok).RequireAuthorization(role);
        }

        endpoints.MapGet("/probe/throws", Throw).AllowAnonymous();
    }

    private static Ok Ok() => TypedResults.Ok();

    private static Ok Throw() => throw new InvalidOperationException("secret internal detail");
}
