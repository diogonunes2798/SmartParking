using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Parking.IntegrationTests.Api;

/// <summary>The OpenAPI document (served in Development) lists every F2 operation by name.</summary>
[Trait("Category", "Integration")]
public sealed class OpenApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    public static TheoryData<string, string, string> Operations => new()
    {
        { "get", "/api/v1/parks", "ListParks" },
        { "post", "/api/v1/parks", "CreatePark" },
        { "delete", "/api/v1/users/{id}/personal-data", "ErasePersonalData" },
        { "get", "/api/v1/parks/nearby", "GetNearbyParks" },
        { "get", "/api/v1/parks/{id}", "GetPark" },
        { "put", "/api/v1/parks/{id}", "UpdatePark" },
        { "get", "/api/v1/slots", "ListSlots" },
        { "post", "/api/v1/slots", "CreateSlot" },
        { "get", "/api/v1/slots/{id}", "GetSlot" },
        { "put", "/api/v1/slots/{id}", "UpdateSlot" },
        { "get", "/api/v1/sensors", "ListSensors" },
        { "post", "/api/v1/sensors", "CreateSensor" },
        { "get", "/api/v1/sensors/{id}", "GetSensor" },
        { "put", "/api/v1/sensors/{id}", "UpdateSensor" },
        { "get", "/api/v1/tariffs", "ListTariffs" },
        { "post", "/api/v1/tariffs", "CreateTariff" },
        { "get", "/api/v1/tariffs/{id}", "GetTariff" },
        { "put", "/api/v1/tariffs/{id}", "EndTariff" },
        { "post", "/api/v1/sessions", "OpenSession" },
        { "get", "/api/v1/sessions/{id}", "GetSession" },
        { "post", "/api/v1/sessions/{id}/extend", "ExtendSession" },
        { "post", "/api/v1/sessions/{id}/close", "CloseSession" },
        { "post", "/api/v1/sessions/{id}/payment", "PaySession" },
        { "get", "/api/v1/reports/occupancy", "GetOccupancyReport" },
        { "get", "/api/v1/reports/revenue", "GetRevenueReport" },
    };

    [Theory]
    [MemberData(nameof(Operations))]
    public async Task Document_F2Operation_IsListedWithItsName(string method, string path, string operationId)
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/openapi/v1.json", ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var document = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        var operation = document.GetProperty("paths").GetProperty(path).GetProperty(method);
        Assert.Equal(operationId, operation.GetProperty("operationId").GetString());
    }
}
