using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using MongoDB.Bson;
using MongoDB.Driver;
using Parking.IntegrationTests.Api.Configuration;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Api.Ingestion;

/// <summary>Helpers for <c>POST /api/v1/occupancy-events</c> and the MongoDB collections it writes.</summary>
internal static class IngestionApi
{
    public const string Database = "parking";
    public const string Route = "/api/v1/occupancy-events";

    public static HttpClient SensorClient(ApiFactory factory) => OperatorApi.Client(factory, "Sensor");

    /// <summary>A park, a slot in it and an active sensor on the slot, created through the API.</summary>
    public static async Task<(Guid ParkId, Guid ZoneId, Guid SlotId, Guid SensorId)> NewSlotWithSensorAsync(ApiFactory factory, CancellationToken ct)
    {
        using var operatorClient = OperatorApi.Client(factory);
        var zoneId = Guid.CreateVersion7();
        var parkId = await OperatorApi.CreateParkAsync(operatorClient, ct, zoneId);
        using var slotResponse = await operatorClient.PostAsJsonAsync("/api/v1/slots", new { parkId, code = $"S-{Guid.CreateVersion7():N}"[..12], vehicleType = "Car" }, ct);
        var slotId = (await OperatorApi.CreatedAsync(slotResponse, ct)).GetProperty("id").GetGuid();
        using var sensorResponse = await operatorClient.PostAsJsonAsync("/api/v1/sensors", new { slotId, model = "magnetic-v1", firmware = "1.0.0" }, ct);
        var sensorId = (await OperatorApi.CreatedAsync(sensorResponse, ct)).GetProperty("id").GetGuid();
        return (parkId, zoneId, slotId, sensorId);
    }

    /// <summary>A valid event body; <paramref name="occurredAt"/> defaults to one minute before now, within the clock skew.</summary>
    public static string EventJson(Guid eventId, Guid sensorId, Guid slotId, string type = "occupied", string? occurredAt = null) =>
        EventJsonAt(eventId, sensorId, slotId, type, occurredAt ?? Utc(DateTimeOffset.UtcNow.AddMinutes(-1)));

    public static string Utc(DateTimeOffset instant) =>
        instant.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", System.Globalization.CultureInfo.InvariantCulture);

    private static string EventJsonAt(Guid eventId, Guid sensorId, Guid slotId, string type, string occurredAt) =>
        $$$"""{"eventId":"{{{eventId}}}","sensorId":"{{{sensorId}}}","slotId":"{{{slotId}}}","type":"{{{type}}}","occurredAt":"{{{occurredAt}}}","sensorType":"magnetic-v1","metadata":{"temperatureC":18.2}}""";

    /// <summary>Posts the text exactly as given, so the stored rejection can be matched by body.</summary>
    public static Task<HttpResponseMessage> PostRawAsync(HttpClient client, string body, CancellationToken ct) =>
        client.PostAsync(Route, new StringContent(body, Encoding.UTF8, new MediaTypeHeaderValue("application/json")), ct);

    public static IMongoCollection<BsonDocument> Collection(MongoFixture mongo, string name) =>
        mongo.Client.GetDatabase(Database).GetCollection<BsonDocument>(name);

    public static async Task<BsonDocument> SingleRejectionAsync(MongoFixture mongo, string body, CancellationToken ct)
    {
        var rejected = await Collection(mongo, "rejected_events").Find(new BsonDocument("body", body)).ToListAsync(ct);
        return Assert.Single(rejected);
    }

    public static async Task<BsonDocument?> StoredEventAsync(MongoFixture mongo, Guid eventId, CancellationToken ct) =>
        await Collection(mongo, "occupancy_events")
            .Find(new BsonDocument("_id", new BsonBinaryData(eventId, GuidRepresentation.Standard)))
            .FirstOrDefaultAsync(ct);
}
