using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Parking.IntegrationTests.Api;
using Parking.IntegrationTests.Api.Configuration;
using Parking.IntegrationTests.Fixtures;
using Parking.IntegrationTests.Rebuild;

namespace Parking.IntegrationTests.Nearby;

/// <summary><see cref="NearbyParksScenarios"/> in variant H: the parks reach Redis through the projectors.</summary>
[Trait("Category", "Integration")]
public sealed class NearbyParksTests(PostgresFixture postgres, MongoFixture mongo, RedisFixture sharedRedis, RebuildRedisFixture redis)
    : NearbyParksScenarios, IClassFixture<RebuildRedisFixture>
{
    protected override async Task<NearbyScene> SceneAsync(bool seed = true) => await CreateAsync(seed);

    [Fact]
    public async Task Get_StateNotReady_Returns503AvailabilityRebuilding()
    {
        await using var scene = await CreateAsync(seed: true);
        await scene.World.Redis.KeyDeleteAsync("state:ready");

        using var response = await scene.Driver.GetAsync("/api/v1/parks/nearby?lat=38.7107&lon=-9.1366&radiusM=1000", Ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.ServiceUnavailable, "availability.rebuilding", Ct);
    }

    private async Task<Scene> CreateAsync(bool seed)
    {
        var world = await RebuildWorld.CreateAsync(postgres, mongo, redis);
        var factory = new ApiFactory(postgres, mongo, sharedRedis);
        var api = factory.WithWebHostBuilder(builder => builder
            .UseSetting("ConnectionStrings:Postgres", world.PostgresConnectionString)
            .UseSetting("ConnectionStrings:Redis", redis.ConnectionString)
            .UseSetting("Mongo:Database", world.MongoDatabase));
        var scene = new Scene(world, factory, api);
        if (seed)
        {
            await scene.SeedAsync();
        }

        await world.Redis.StringSetAsync("state:ready", "1");
        return scene;
    }

    private sealed class Scene(RebuildWorld world, ApiFactory factory, WebApplicationFactory<Program> api) : NearbyScene
    {
        public RebuildWorld World => world;

        public override HttpClient Client(string? role)
        {
            var client = api.CreateClient();
            if (role is not null)
            {
                client.DefaultRequestHeaders.Authorization = new("Bearer", factory.Tokens.Create([role]));
            }

            return client;
        }

        public override async Task SettleAsync()
        {
            await world.PublishAsync();
            await world.DrainDomainAsync();
        }

        public override async ValueTask DisposeAsync()
        {
            await base.DisposeAsync();
            await api.DisposeAsync();
            await factory.DisposeAsync();
            await world.DisposeAsync();
        }

        protected override async Task OccupyOneSlotAsync(Guid parkId)
        {
            await using var command = world.DataSource.CreateCommand("SELECT id FROM core.slots WHERE park_id = $1");
            command.Parameters.AddWithValue(parkId);
            await world.EventOnSlotAsync(parkId, (Guid)(await command.ExecuteScalarAsync(Ct))!, "occupied");
            await world.DrainOccupancyAsync();
        }
    }
}
