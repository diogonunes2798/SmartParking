using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Parking.IntegrationTests.Api.Configuration;
using Parking.IntegrationTests.Api.Ingestion;

namespace Parking.IntegrationTests.Api.Availability;

/// <summary><see cref="AvailabilityScenarios"/> in variant V-PG: the same parks, built through the API.</summary>
[Trait("Category", "Integration")]
public sealed class AvailabilityVpgTests(VpgApiFactory factory) : AvailabilityScenarios, IClassFixture<VpgApiFactory>
{
    protected override async Task<AvailabilityWorld> StateAsync()
    {
        var world = new World(factory);
        await world.BuildAsync();
        return world;
    }

    private sealed class World(VpgApiFactory factory) : AvailabilityWorld
    {
        private readonly Dictionary<Guid, Guid> sensors = [];

        public async Task BuildAsync()
        {
            P1 = await ParkAsync(Operator);
            P2 = await ParkAsync(Operator);
            P3 = await ParkAsync(Guid.CreateVersion7());
            FreeCarSlotOfP1 = await SlotsAsync(P1, "Car", free: 2, occupied: 1);
            await SlotsAsync(P1, "Van", free: 1, occupied: 1);
            await InactiveSlotAsync(P1);
            await SlotsAsync(P2, "Car", free: 1, occupied: 1);
            await SlotsAsync(P2, "Motorcycle", free: 1, occupied: 0);
            await SlotsAsync(P3, "Car", free: 1, occupied: 0);
        }

        public override HttpClient Client(string? role = "Driver")
        {
            var client = factory.CreateClient();
            if (role is not null)
            {
                client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", factory.Tokens.Create([role]));
            }

            return client;
        }

        public override async Task OccupyAsync(Guid slotId)
        {
            using var sensor = IngestionApi.SensorClient(factory);
            var now = IngestionApi.Utc(factory.Clock.GetUtcNow());
            using var response = await IngestionApi.PostRawAsync(
                sensor, IngestionApi.EventJson(Guid.CreateVersion7(), sensors[slotId], slotId, occurredAt: now), Ct);
            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        }

        public override ValueTask DisposeAsync() => ValueTask.CompletedTask;

        private async Task<Guid> ParkAsync(Guid operatorId)
        {
            using var client = OperatorApi.Client(factory);
            var body = new { name = "Park", latitude = 38.7, longitude = -9.1, capacity = 100, type = "Garage", operatorId, zoneId = Z1 };
            using var response = await client.PostAsJsonAsync("/api/v1/parks", body, Ct);
            return (await OperatorApi.CreatedAsync(response, Ct)).GetProperty("id").GetGuid();
        }

        private async Task<Guid> SlotsAsync(Guid parkId, string type, int free, int occupied)
        {
            var lastFree = Guid.Empty;
            for (var i = 0; i < free + occupied; i++)
            {
                var slotId = await SlotAsync(parkId, type);
                if (i < occupied)
                {
                    await OccupyAsync(slotId);
                }
                else
                {
                    lastFree = slotId;
                }
            }

            return lastFree;
        }

        private async Task InactiveSlotAsync(Guid parkId)
        {
            var slotId = await SlotAsync(parkId, "Car");
            using var client = OperatorApi.Client(factory);
            using var response = await client.PutAsJsonAsync(
                $"/api/v1/slots/{slotId}", new { parkId, code = $"I-{slotId:N}"[..20], vehicleType = "Car", isActive = false }, Ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        /// <summary>A slot and its sensor.</summary>
        private async Task<Guid> SlotAsync(Guid parkId, string type)
        {
            using var client = OperatorApi.Client(factory);
            using var slot = await client.PostAsJsonAsync("/api/v1/slots", new { parkId, code = $"S-{Guid.CreateVersion7():N}"[..20], vehicleType = type }, Ct);
            var slotId = (await OperatorApi.CreatedAsync(slot, Ct)).GetProperty("id").GetGuid();
            using var sensor = await client.PostAsJsonAsync("/api/v1/sensors", new { slotId, model = "magnetic-v1", firmware = "1.0.0" }, Ct);
            sensors[slotId] = (await OperatorApi.CreatedAsync(sensor, Ct)).GetProperty("id").GetGuid();
            return slotId;
        }
    }
}
