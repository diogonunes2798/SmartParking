using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Parking.IntegrationTests.Api;
using Parking.IntegrationTests.Api.Configuration;
using Parking.IntegrationTests.Api.Ingestion;

namespace Parking.IntegrationTests.Nearby;

/// <summary>
/// <see cref="NearbyParksScenarios"/> in the variants without a bus. A radius takes in every park of the
/// database, so each scene has its own.
/// </summary>
public abstract class MonolithicNearbyParksScenarios : NearbyParksScenarios
{
    /// <summary>An API of the variant over an empty database of its own, started.</summary>
    protected abstract Task<ApiFactory> FactoryAsync();

    protected override async Task<NearbyScene> SceneAsync(bool seed = true)
    {
        var factory = await FactoryAsync();
        var scene = new Scene(factory);
        if (seed)
        {
            await scene.SeedAsync();
        }

        return scene;
    }

    private sealed class Scene(ApiFactory factory) : NearbyScene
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
            using var catalogue = OperatorApi.Client(factory);
            using var slots = await catalogue.GetAsync($"/api/v1/slots?parkId={parkId}", Ct);
            var slotId = (await OperatorApi.OkAsync(slots, Ct))[0].GetProperty("id").GetGuid();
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
