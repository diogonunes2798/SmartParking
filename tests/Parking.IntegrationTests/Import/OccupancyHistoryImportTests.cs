using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;
using Parking.Application.Ingestion;
using Parking.Application.Projection;
using Parking.Domain.Common;
using Parking.Infrastructure.Mongo;
using Parking.IntegrationTests.Analytics;
using Parking.IntegrationTests.Api;
using Parking.IntegrationTests.Api.Ingestion;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Import;

/// <summary>
/// The bulk load of the history (F5-PLAN, step 7): what it stores has to be what the API would have
/// left after projecting the event, or the load would measure a different database.
/// </summary>
[Trait("Category", "Integration")]
public sealed class OccupancyHistoryImportTests(PostgresFixture postgres, MongoFixture mongo, RedisFixture redis)
{
    private static readonly DateTimeOffset Now = new(2027, 4, 1, 2, 30, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ImportAsync_Event_HasTheShapeOfAProjectedApiEvent()
    {
        await using var factory = new ApiFactory(postgres, mongo, redis);
        var (parkId, zoneId, slotId, sensorId) = await IngestionApi.NewSlotWithSensorAsync(factory, Ct);
        using var client = IngestionApi.SensorClient(factory);
        var acceptedId = Guid.CreateVersion7();
        var occurredAt = DateTimeOffset.FromUnixTimeMilliseconds(DateTimeOffset.UtcNow.AddMinutes(-1).ToUnixTimeMilliseconds());
        using var response = await IngestionApi.PostRawAsync(
            client, IngestionApi.EventJson(acceptedId, sensorId, slotId, occurredAt: IngestionApi.Utc(occurredAt)), Ct);
        Assert.True(response.IsSuccessStatusCode);
        // What the projector does once it has applied the event.
        await factory.Services.GetRequiredService<IPendingEvents>().ClearAsync([acceptedId], Ct);
        var importedId = Guid.CreateVersion7();
        var database = factory.Services.GetRequiredService<IMongoDatabase>();
        var services = new ServiceCollection().AddSingleton(database).AddMongoEventImport().BuildServiceProvider();
        var imported = new OccupancyEvent(
            importedId, sensorId, slotId, parkId, zoneId, "occupied", occurredAt, Now, "magnetic-v1", """{"temperatureC":18.2}""");

        await services.GetRequiredService<IOccupancyEventImport>().ImportAsync([imported with { ReceivedAt = occurredAt }], Ct);

        var expected = await IngestionApi.StoredEventAsync(mongo, acceptedId, Ct);
        var actual = await IngestionApi.StoredEventAsync(mongo, importedId, Ct);
        Assert.NotNull(expected);
        Assert.NotNull(actual);
        Assert.Equal(
            expected.Select(element => (element.Name, element.Value.BsonType)),
            actual.Select(element => (element.Name, element.Value.BsonType)));
        foreach (var name in expected.Names.Where(name => name is not ("_id" or "receivedAt")))
        {
            Assert.Equal(expected[name], actual[name]);
        }

        Assert.Equal(actual["occurredAt"], actual["receivedAt"]);
    }

    [Fact]
    public async Task HandleAsync_MoreThanOneBatch_StoresEveryEventAsReceivedWhenItOccurred()
    {
        await using var world = await CreateWorldAsync();
        var slot = Guid.CreateVersion7();
        var events = Events(slot, ImportOccupancyHistory.BatchSize + 1).ToList();

        var result = await ImportAsync(world, events);

        Assert.True(result.IsSuccess);
        Assert.Equal(events.Count, result.Value);
        var stored = await Stored(world).Find(FilterDefinition<BsonDocument>.Empty).ToListAsync(Ct);
        Assert.Equal(events.Count, stored.Count);
        Assert.All(stored, document =>
        {
            Assert.Equal(document["occurredAt"], document["receivedAt"]);
            Assert.False(document.Contains("pending"));
            Assert.False(document.Contains("expireAt"));
        });
    }

    [Fact]
    public async Task HandleAsync_ThenAggregation_ComputesTheImportedHours()
    {
        await using var world = await CreateWorldAsync();
        var (_, slots) = await world.SeedAsync((VehicleType.Car, true));
        var slot = slots[0].Id;
        var start = new DateTimeOffset(2027, 1, 10, 8, 0, 0, TimeSpan.Zero);
        await ImportAsync(world, [Event(slot, "occupied", start), Event(slot, "free", start.AddMinutes(30))]);

        await world.Aggregator.RunAsync(Ct);

        var hours = await world.RowsAsync("hour", slot);
        Assert.Equal((start, 1800m, 3600m, 2), hours[0]);
    }

    [Fact]
    public async Task HandleAsync_AfterAnAggregationRun_RefusesAndStoresNothing()
    {
        await using var world = await CreateWorldAsync();
        var (park, slots) = await world.SeedAsync((VehicleType.Car, true));
        await world.AppendAsync(park.Id, park.ZoneId, slots[0].Id, "occupied", Now.AddHours(-3));
        await world.Aggregator.RunAsync(Ct);

        var result = await ImportAsync(world, [Event(slots[0].Id, "free", Now.AddDays(-30))]);

        Assert.Equal(IngestionErrors.HistoryAlreadyAggregated, result.Error?.Code);
        Assert.Equal(1, await Stored(world).CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty, cancellationToken: Ct));
    }

    [Fact]
    public async Task HandleAsync_AnEventAlreadyStored_Fails()
    {
        await using var world = await CreateWorldAsync();
        var stored = Event(Guid.CreateVersion7(), "occupied", Now.AddDays(-1));
        await ImportAsync(world, [stored]);

        await Assert.ThrowsAsync<MongoBulkWriteException<BsonDocument>>(() => ImportAsync(world, [stored]));
    }

    private Task<AggregationWorld> CreateWorldAsync() => AggregationWorld.CreateAsync(
        postgres, mongo, redis, Now,
        configure: services => services.AddMongoEventImport().AddScoped<ImportOccupancyHistory>());

    private static async Task<Result<long>> ImportAsync(AggregationWorld world, IEnumerable<OccupancyEvent> events)
    {
        await using var scope = world.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ImportOccupancyHistory>().HandleAsync(events, Ct);
    }

    private IMongoCollection<BsonDocument> Stored(AggregationWorld world) =>
        mongo.Client.GetDatabase(world.MongoDatabase).GetCollection<BsonDocument>("occupancy_events");

    private static IEnumerable<OccupancyEvent> Events(Guid slot, int count) =>
        Enumerable.Range(0, count).Select(i => Event(slot, i % 2 == 0 ? "occupied" : "free", Now.AddDays(-30).AddSeconds(i)));

    /// <summary>An event as a generator hands it over: the reception instant is for the load to set.</summary>
    private static OccupancyEvent Event(Guid slot, string type, DateTimeOffset occurredAt) => new(
        Guid.CreateVersion7(), Guid.CreateVersion7(), slot, Guid.CreateVersion7(), Guid.CreateVersion7(), type,
        occurredAt, default, "magnetic-v1", null);
}
