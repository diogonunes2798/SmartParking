using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Parking.IntegrationTests.Api;

namespace Parking.IntegrationTests.Security;

/// <summary>
/// L2, RBAC (spec section 8; security.md): every endpoint states who may call it, each operation
/// has exactly the role of the specification, and only health and the development documentation
/// are anonymous. A new endpoint fails here until it is added to the table.
/// </summary>
[Trait("Category", "Integration")]
public sealed class AuthorizationMatrixTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static readonly Dictionary<string, string> Expected = new(StringComparer.Ordinal)
    {
        ["SubmitOccupancyEvent"] = "Sensor",
        ["OpenSession"] = "Driver",
        ["ExtendSession"] = "Driver",
        ["CloseSession"] = "Driver",
        ["PaySession"] = "Driver",
        ["GetSession"] = "Driver",
        ["GetAvailability"] = "Driver",
        ["GetNearbyParks"] = "Driver",
        ["GetOccupancyReport"] = "MunicipalManager",
        ["GetRevenueReport"] = "MunicipalManager",
        ["CreatePark"] = "ParkOperator",
        ["GetPark"] = "ParkOperator",
        ["ListParks"] = "ParkOperator",
        ["UpdatePark"] = "ParkOperator",
        ["CreateSlot"] = "ParkOperator",
        ["GetSlot"] = "ParkOperator",
        ["ListSlots"] = "ParkOperator",
        ["UpdateSlot"] = "ParkOperator",
        ["CreateSensor"] = "ParkOperator",
        ["GetSensor"] = "ParkOperator",
        ["ListSensors"] = "ParkOperator",
        ["UpdateSensor"] = "ParkOperator",
        ["CreateTariff"] = "ParkOperator",
        ["EndTariff"] = "ParkOperator",
        ["GetTariff"] = "ParkOperator",
        ["ListTariffs"] = "ParkOperator",
        ["ErasePersonalData"] = "Admin",
    };

    [Fact]
    [Trait("Scenario", "L2")]
    public void Endpoints_EveryOne_StatesItsRole()
    {
        var endpoints = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            // The test-only probes of ApiFactory.
            .Where(endpoint => !endpoint.RoutePattern.RawText!.Contains("probe", StringComparison.OrdinalIgnoreCase))
            .ToList();
        var secured = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var endpoint in endpoints)
        {
            var route = endpoint.RoutePattern.RawText!;
            var anonymous = endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null;
            var policies = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>().Select(data => data.Policy).ToList();
            if (anonymous)
            {
                Assert.True(
                    route.Contains("health", StringComparison.Ordinal) || route.Contains("openapi", StringComparison.Ordinal) || route.Contains("scalar", StringComparison.Ordinal),
                    $"{route} is anonymous.");
                continue;
            }

            var name = endpoint.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName ?? route;
            Assert.True(policies is [not null], $"{name} does not state exactly one policy.");
            secured.Add(name, policies[0]!);
        }

        Assert.Equal(Expected.OrderBy(pair => pair.Key), secured.OrderBy(pair => pair.Key));
    }
}
