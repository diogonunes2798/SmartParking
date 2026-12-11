using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Parking.IntegrationTests.Api.Availability;

public abstract class AvailabilityScenarios
{
    protected static CancellationToken Ct => TestContext.Current.CancellationToken;

    protected abstract Task<AvailabilityWorld> StateAsync();

    [Fact]
    [Trait("Scenario", "C1")]
    public async Task Get_ByPark_CountsEqualTheRealStateByVehicleType()
    {
        await using var world = await StateAsync();

        var body = await GetOkAsync(world, $"parkId={world.P1}");

        Assert.Equal("Park", body.GetProperty("scope").GetString());
        Assert.Equal(world.P1, body.GetProperty("id").GetGuid());
        Assert.Equal((2L, 0L, 1L), Free(body));
        Assert.Equal(3, body.GetProperty("total").GetInt64());
        Assert.False(body.TryGetProperty("parks", out _));
    }

    [Fact]
    [Trait("Scenario", "C1")]
    public async Task Get_ByZone_SumsEveryParkOfTheZone()
    {
        await using var world = await StateAsync();

        var body = await GetOkAsync(world, $"zoneId={world.Z1}");

        // P1 (2 Car, 1 Van) + P2 (1 Car, 1 Motorcycle) + P3 (1 Car), all in the zone.
        Assert.Equal((4L, 1L, 1L), Free(body));
        Assert.Equal(6, body.GetProperty("total").GetInt64());
    }

    [Fact]
    [Trait("Scenario", "C1")]
    public async Task Get_ByOperator_SumsItsParksAndListsThem()
    {
        await using var world = await StateAsync();

        var body = await GetOkAsync(world, $"operatorId={world.Operator}");

        Assert.Equal((3L, 1L, 1L), Free(body));
        Assert.Equal(5, body.GetProperty("total").GetInt64());
        var parks = body.GetProperty("parks").EnumerateArray().ToDictionary(p => p.GetProperty("parkId").GetGuid());
        Assert.Equal(new[] { world.P1, world.P2 }.Order(), parks.Keys.Order());
        Assert.Equal((2L, 0L, 1L), Free(parks[world.P1]));
        Assert.Equal((1L, 1L, 0L), Free(parks[world.P2]));
    }

    [Fact]
    [Trait("Scenario", "C1")]
    public async Task Get_WithVehicleType_ReturnsOnlyThatType()
    {
        await using var world = await StateAsync();

        var body = await GetOkAsync(world, $"zoneId={world.Z1}&vehicleType=Car");

        var free = body.GetProperty("free");
        Assert.Equal(4, free.GetProperty("Car").GetInt64());
        Assert.False(free.TryGetProperty("Van", out _));
        Assert.Equal(4, body.GetProperty("total").GetInt64());
    }

    [Fact]
    [Trait("Scenario", "C1")]
    public async Task Get_UnknownPark_ReturnsZeroCounts()
    {
        await using var world = await StateAsync();

        var body = await GetOkAsync(world, $"parkId={Guid.CreateVersion7()}");

        Assert.Equal((0L, 0L, 0L), Free(body));
        Assert.Equal(0, body.GetProperty("total").GetInt64());
    }

    [Fact]
    [Trait("Scenario", "C1")]
    public async Task Get_AfterAnEventChangesState_ReflectsItAtOnceWithoutCache()
    {
        await using var world = await StateAsync();
        Assert.Equal((2L, 0L, 1L), Free(await GetOkAsync(world, $"parkId={world.P1}")));

        await world.OccupyAsync(world.FreeCarSlotOfP1);

        Assert.Equal((1L, 0L, 1L), Free(await GetOkAsync(world, $"parkId={world.P1}")));
    }

    [Theory]
    [InlineData("")]
    [InlineData("vehicleType=Car")]
    [InlineData("parkId=00000000-0000-0000-0000-000000000000")]
    [InlineData("parkId=11111111-1111-1111-1111-111111111111&zoneId=22222222-2222-2222-2222-222222222222")]
    [InlineData("parkId=11111111-1111-1111-1111-111111111111&vehicleType=Truck")]
    [InlineData("parkId=not-a-guid")]
    public async Task Get_InvalidQuery_Returns400(string query)
    {
        await using var world = await StateAsync();

        using var response = await world.Client().GetAsync($"/api/v1/availability?{query}", Ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.BadRequest, "validation-failed", Ct);
    }

    [Theory]
    [InlineData("Sensor", HttpStatusCode.Forbidden)]
    [InlineData("ParkOperator", HttpStatusCode.Forbidden)]
    [InlineData(null, HttpStatusCode.Unauthorized)]
    public async Task Get_WithoutDriverRole_IsRefused(string? role, HttpStatusCode expected)
    {
        await using var world = await StateAsync();

        using var response = await world.Client(role).GetAsync($"/api/v1/availability?parkId={world.P1}", Ct);

        Assert.Equal(expected, response.StatusCode);
    }

    /// <summary>The counts of a response as (Car, Motorcycle, Van).</summary>
    private static (long Car, long Motorcycle, long Van) Free(JsonElement body)
    {
        var free = body.GetProperty("free");
        return (free.GetProperty("Car").GetInt64(), free.GetProperty("Motorcycle").GetInt64(), free.GetProperty("Van").GetInt64());
    }

    private static async Task<JsonElement> GetOkAsync(AvailabilityWorld world, string query)
    {
        using var response = await world.Client().GetAsync($"/api/v1/availability?{query}", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    /// <summary>
    /// Three parks in one zone (P1 and P2 of one operator, P3 of another), and slots with events:
    /// P1: 3 Car (1 occupied), 2 Van (1 occupied), 1 inactive Car; P2: 2 Car (1 occupied), 1 Motorcycle;
    /// P3: 1 Car. So free: P1 2 Car and 1 Van; P2 1 Car and 1 Motorcycle; P3 1 Car.
    /// </summary>
}
