using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Parking.Infrastructure.Redis.Occupancy;
using Parking.IntegrationTests.Fixtures;
using StackExchange.Redis;

namespace Parking.IntegrationTests.Api.Availability;

/// <summary><see cref="AvailabilityScenarios"/> in variant H: the state the projectors keep in Redis, written by the same script.</summary>
[Trait("Category", "Integration")]
public sealed class AvailabilityTests(PostgresFixture postgres, MongoFixture mongo, RedisFixture redis) : AvailabilityScenarios
{
    private const long T = 1_798_000_000_000;

    protected override async Task<AvailabilityWorld> StateAsync() => await SeedAsync(ready: true);

    [Fact]
    public async Task Get_StateNotReady_Returns503Rebuilding()
    {
        await using var world = await SeedAsync(ready: false);

        using var response = await world.Client().GetAsync($"/api/v1/availability?parkId={world.P1}", Ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.ServiceUnavailable, "availability.rebuilding", Ct);
    }

    private async Task<World> SeedAsync(bool ready)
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

    private sealed class World : AvailabilityWorld
    {
        private readonly ApiFactory factory;
        private readonly Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> api;

        public World(PostgresFixture postgres, MongoFixture mongo, RedisFixture redis)
        {
            Db = redis.Connection.GetDatabase();
            (P1, P2, P3) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
            factory = new ApiFactory(postgres, mongo, redis);
            api = factory.WithWebHostBuilder(builder => builder.UseSetting("Redis:Availability:ReadyKey", ReadyKey));
        }

        public IDatabase Db { get; }

        public string ReadyKey { get; } = $"state:ready:test:{Guid.CreateVersion7():N}";

        public new Guid FreeCarSlotOfP1
        {
            get => base.FreeCarSlotOfP1;
            set => base.FreeCarSlotOfP1 = value;
        }

        public override async Task OccupyAsync(Guid slotId) =>
            await OccupancyScript.ApplyEventAsync(Db, new OccupancyChange(slotId, Guid.CreateVersion7(), "occupied", T + 100), Ct);

        public override HttpClient Client(string? role = "Driver")
        {
            var client = api.CreateClient();
            if (role is not null)
            {
                client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", factory.Tokens.Create([role]));
            }

            return client;
        }

        public override async ValueTask DisposeAsync()
        {
            await api.DisposeAsync();
            await factory.DisposeAsync();
        }
    }
}
