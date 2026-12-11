using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Parking.IntegrationTests.Api;
using Parking.IntegrationTests.Api.Configuration;
using Parking.IntegrationTests.Api.Ingestion;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Nearby;

/// <summary><see cref="NearbyParksScenarios"/> in variant V-PG. A radius takes in every park of the database, so each scene has its own.</summary>
[Trait("Category", "Integration")]
public sealed class NearbyParksVpgTests(PostgresFixture postgres, MongoFixture mongo, RedisFixture redis) : NearbyParksScenarios
{
    protected override async Task<NearbyScene> SceneAsync(bool seed = true)
    {
        var factory = new VpgApiFactory(postgres, mongo, redis);
        await factory.InitializeAsync();
        var scene = new Scene(factory);
        if (seed)
        {
            await scene.SeedAsync();
        }

        return scene;
    }

    private sealed class Scene(VpgApiFactory factory) : NearbyScene
    {
        public override HttpClient Client(string? role)
        {
            var client = factory.CreateClient();
            if (role is not null)
            {
                client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", factory.Tokens.Create([role]));
            }

            return client;
        }

        public override Task SettleAsync() => Task.CompletedTask;

        public override async ValueTask DisposeAsync()
        {
            await base.DisposeAsync();
            await factory.DisposeAsync();
        }

        protected override async Task OccupyOneSlotAsync(Guid parkId)
        {
            await using var command = ((IRelationalTestDatabase)factory.Database).DataSource.CreateCommand("SELECT id FROM core.slots WHERE park_id = $1 LIMIT 1");
            command.Parameters.AddWithValue(parkId);
            var slotId = (Guid)(await command.ExecuteScalarAsync(Ct))!;
            using var operatorClient = OperatorApi.Client(factory);
            using var created = await operatorClient.PostAsJsonAsync("/api/v1/sensors", new { slotId, model = "magnetic-v1", firmware = "1.0.0" }, Ct);
            var sensorId = (await OperatorApi.CreatedAsync(created, Ct)).GetProperty("id").GetGuid();
            using var sensor = IngestionApi.SensorClient(factory);
            using var response = await IngestionApi.PostRawAsync(
                sensor, IngestionApi.EventJson(Guid.CreateVersion7(), sensorId, slotId, occurredAt: IngestionApi.Utc(factory.Clock.GetUtcNow())), Ct);
            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        }
    }
}
