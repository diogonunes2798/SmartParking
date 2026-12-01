using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Parking.Infrastructure.Redis.Occupancy;
using Parking.IntegrationTests.Fixtures;
using StackExchange.Redis;

namespace Parking.IntegrationTests.Api.Availability;

/// <summary>
/// C1 (spec section 12): the counts GET /availability returns equal the real state, by park, zone
/// and operator and by vehicle type. The state is seeded in Redis through the Lua script (the same
/// code the projectors run), the answer is read straight from Redis with no cache in between
/// (performance.md), and 503 availability.rebuilding stands while state:ready is missing (section 7.3).
/// </summary>
[Trait("Category", "Integration")]
public sealed class AvailabilityTests(PostgresFixture postgres, MongoFixture mongo, RedisFixture redis)
{
    private const long T = 1_798_000_000_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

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

        await OccupancyScript.ApplyEventAsync(
            world.Db, new OccupancyChange(world.FreeCarSlotOfP1, Guid.CreateVersion7(), "occupied", T + 100), Ct);

        Assert.Equal((1L, 0L, 1L), Free(await GetOkAsync(world, $"parkId={world.P1}")));
    }

    [Fact]
    public async Task Get_StateNotReady_Returns503Rebuilding()
    {
        await using var world = await StateAsync(ready: false);

        using var response = await world.Client().GetAsync($"/api/v1/availability?parkId={world.P1}", Ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.ServiceUnavailable, "availability.rebuilding", Ct);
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

    private static async Task<JsonElement> GetOkAsync(World world, string query)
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
    private async Task<World> StateAsync(bool ready = true)
    {
        var world = new World(postgres, mongo, redis);
        var db = world.Db;
        await Park(db, world.P1, world.Z1, world.Operator);
        await Park(db, world.P2, world.Z1, world.Operator);
        await Park(db, world.P3, world.Z1, Guid.CreateVersion7());

        world.FreeCarSlotOfP1 = await AddSlotsAsync(db, world.P1, "Car", free: 2, occupied: 1);
        await AddSlotsAsync(db, world.P1, "Van", free: 1, occupied: 1);
        await OccupancyScript.ApplySlotAsync(db, new SlotConfiguration(Guid.CreateVersion7(), 1, world.P1, "Car", false), Ct);
        await AddSlotsAsync(db, world.P2, "Car", free: 1, occupied: 1);
        await AddSlotsAsync(db, world.P2, "Motorcycle", free: 1, occupied: 0);
        await AddSlotsAsync(db, world.P3, "Car", free: 1, occupied: 0);

        if (ready)
        {
            await db.StringSetAsync(world.ReadyKey, "1");
        }

        return world;
    }

    private static async Task Park(IDatabase db, Guid parkId, Guid zoneId, Guid operatorId) =>
        await OccupancyScript.ApplyParkAsync(db, new ParkConfiguration(parkId, 1, zoneId, operatorId, "Park", 100, "Garage", 38.7, -9.1), Ct);

    /// <summary>Adds active slots of a type; returns the id of one of the free ones (the last).</summary>
    private static async Task<Guid> AddSlotsAsync(IDatabase db, Guid parkId, string type, int free, int occupied)
    {
        var lastFree = Guid.Empty;
        for (var i = 0; i < free + occupied; i++)
        {
            var slotId = Guid.CreateVersion7();
            await OccupancyScript.ApplySlotAsync(db, new SlotConfiguration(slotId, 1, parkId, type, true), Ct);
            if (i < occupied)
            {
                await OccupancyScript.ApplyEventAsync(db, new OccupancyChange(slotId, Guid.CreateVersion7(), "occupied", T), Ct);
            }
            else
            {
                lastFree = slotId;
            }
        }

        return lastFree;
    }

    private sealed class World : IAsyncDisposable
    {
        private readonly ApiFactory factory;
        private readonly Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> api;

        public World(PostgresFixture postgres, MongoFixture mongo, RedisFixture redis)
        {
            Db = redis.Connection.GetDatabase();
            factory = new ApiFactory(postgres, mongo, redis);
            api = factory.WithWebHostBuilder(builder => builder.UseSetting("Redis:Availability:ReadyKey", ReadyKey));
        }

        public IDatabase Db { get; }

        public string ReadyKey { get; } = $"state:ready:test:{Guid.CreateVersion7():N}";

        public Guid P1 { get; } = Guid.CreateVersion7();

        public Guid P2 { get; } = Guid.CreateVersion7();

        public Guid P3 { get; } = Guid.CreateVersion7();

        public Guid Z1 { get; } = Guid.CreateVersion7();

        public Guid Operator { get; } = Guid.CreateVersion7();

        public Guid FreeCarSlotOfP1 { get; set; }

        public HttpClient Client(string? role = "Driver")
        {
            var client = api.CreateClient();
            if (role is not null)
            {
                client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", factory.Tokens.Create([role]));
            }

            return client;
        }

        public async ValueTask DisposeAsync()
        {
            await api.DisposeAsync();
            await factory.DisposeAsync();
        }
    }
}
