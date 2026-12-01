using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Parking.IntegrationTests.Api.Ingestion;
using Parking.IntegrationTests.Fixtures;
using Parking.IntegrationTests.Projection;

namespace Parking.IntegrationTests.Api.Availability;

/// <summary>
/// C1 through the whole pipeline (spec section 12): events accepted by the API, applied by the
/// projector, and read back through GET /availability give the counts of the real state.
/// </summary>
[Trait("Category", "Integration")]
public sealed class AvailabilityEndToEndTests(PostgresFixture postgres, MongoFixture mongo, RedisFixture redis)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("Scenario", "C1")]
    public async Task Get_AfterIngestedEventsAreProjected_CountsEqualTheRealState()
    {
        await using var world = new ProjectionWorld(postgres, mongo, redis);
        var parkId = Guid.CreateVersion7();
        var zoneId = Guid.CreateVersion7();
        var slots = new List<(Guid SlotId, Guid SensorId)>();
        for (var i = 0; i < 3; i++)
        {
            var created = await IngestionApi.NewSlotWithSensorAsync(world.Factory, Ct);
            await world.ConfigureAsync(parkId, zoneId, created.SlotId, Ct);
            slots.Add((created.SlotId, created.SensorId));
        }

        await world.Redis.StringSetAsync(world.ReadyKey, "1");
        using var sensor = world.SensorClient();
        using var driver = world.DriverClient();
        var now = world.Factory.Clock.GetUtcNow();
        var projector = world.Projector();

        Assert.Equal(3, await FreeCarsAsync(driver, parkId));

        await PostAsync(sensor, slots[0], "occupied", now.AddMinutes(-5));
        await PostAsync(sensor, slots[1], "occupied", now.AddMinutes(-4));
        await ProjectionWorld.DrainAsync(projector, Ct);
        Assert.Equal(1, await FreeCarsAsync(driver, parkId));
        Assert.Equal(1, await FreeCarsAsync(driver, parkId, "zoneId", zoneId));

        await PostAsync(sensor, slots[0], "free", now.AddMinutes(-3));
        await ProjectionWorld.DrainAsync(projector, Ct);
        Assert.Equal(2, await FreeCarsAsync(driver, parkId));
    }

    private static async Task PostAsync(HttpClient client, (Guid SlotId, Guid SensorId) slot, string type, DateTimeOffset at)
    {
        using var response = await IngestionApi.PostRawAsync(client, IngestionApi.EventJson(Guid.CreateVersion7(), slot.SensorId, slot.SlotId, type, IngestionApi.Utc(at)), Ct);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
    }

    private static async Task<long> FreeCarsAsync(HttpClient driver, Guid id, string scope = "parkId", Guid? scopeId = null)
    {
        using var response = await driver.GetAsync($"/api/v1/availability?{scope}={scopeId ?? id}&vehicleType=Car", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("free").GetProperty("Car").GetInt64();
    }
}
