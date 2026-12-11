using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;
using Parking.Infrastructure.Mongo.Monolithic;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Mongo.Monolithic;

/// <summary>
/// mongodb.md: every new query states the index it uses, and a test checks the plan of the hot ones. Each
/// case here is one query of V-MG and the index that has to serve it.
/// </summary>
[Trait("Category", "Integration")]
public sealed class MonolithicIndexPlanTests(MongoFixture mongo) : IClassFixture<MongoFixture>, IAsyncLifetime
{
    private static readonly BsonBinaryData Id = new(Guid.CreateVersion7(), GuidRepresentation.Standard);

    private VmgDatabase database = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        database = new VmgDatabase(mongo);
        await database.Services.GetRequiredService<MonolithicSchema>().EnsureAsync(Ct);
        // Some documents, so that the planner has something to weigh an index against.
        foreach (var collection in new[] { "slots", "sensors", "sessions", "tariffs", "vehicles", "parks", "occupancy_hour", "audit_entries" })
        {
            await database.Collection(collection).InsertManyAsync(
                Enumerable.Range(0, 30).Select(i => new BsonDocument
                {
                    { "_id", new BsonBinaryData(Guid.CreateVersion7(), GuidRepresentation.Standard) },
                    { "parkId", new BsonBinaryData(Guid.CreateVersion7(), GuidRepresentation.Standard) },
                    { "slotId", new BsonBinaryData(Guid.CreateVersion7(), GuidRepresentation.Standard) },
                    { "vehicleId", new BsonBinaryData(Guid.CreateVersion7(), GuidRepresentation.Standard) },
                    { "zoneId", new BsonBinaryData(Guid.CreateVersion7(), GuidRepresentation.Standard) },
                    { "userId", new BsonBinaryData(Guid.CreateVersion7(), GuidRepresentation.Standard) },
                    { "entityId", new BsonBinaryData(Guid.CreateVersion7(), GuidRepresentation.Standard) },
                    { "code", $"S-{i}" },
                    { "status", i % 2 == 0 ? "Open" : "Closed" },
                    { "plateIndex", $"p{i}" },
                    { "validFrom", DateTime.UtcNow.AddDays(i) },
                    { "periodStart", DateTime.UtcNow.AddHours(i) },
                    { "location", new BsonDocument { { "type", "Point" }, { "coordinates", new BsonArray { -9.1 + (i * 0.001), 38.7 } } } },
                }),
                cancellationToken: Ct);
        }
    }

    public ValueTask DisposeAsync() => database.DisposeAsync();

    [Theory]
    [InlineData("slots", """{ "parkId": { "$binary": { "base64": "AAAAAAAAAAAAAAAAAAAAAA==", "subType": "04" } }, "code": "S-1" }""", "uq_slots_park_code")]
    [InlineData("slots", """{ "parkId": { "$binary": { "base64": "AAAAAAAAAAAAAAAAAAAAAA==", "subType": "04" } } }""", "uq_slots_park_code")]
    [InlineData("sensors", """{ "slotId": { "$binary": { "base64": "AAAAAAAAAAAAAAAAAAAAAA==", "subType": "04" } } }""", "ix_sensors_slot")]
    [InlineData("tariffs", """{ "zoneId": { "$binary": { "base64": "AAAAAAAAAAAAAAAAAAAAAA==", "subType": "04" } }, "validFrom": { "$lte": { "$date": "2027-01-04T00:00:00Z" } } }""", "ix_tariffs_zone_from")]
    [InlineData("vehicles", """{ "plateIndex": "p1" }""", "ix_vehicles_plate_index")]
    [InlineData("vehicles", """{ "userId": { "$binary": { "base64": "AAAAAAAAAAAAAAAAAAAAAA==", "subType": "04" } } }""", "ix_vehicles_user")]
    [InlineData("parks", """{ "zoneId": { "$binary": { "base64": "AAAAAAAAAAAAAAAAAAAAAA==", "subType": "04" } } }""", "ix_parks_zone")]
    [InlineData("parks", """{ "operatorId": { "$binary": { "base64": "AAAAAAAAAAAAAAAAAAAAAA==", "subType": "04" } } }""", "ix_parks_operator")]
    [InlineData("occupancy_hour", """{ "periodStart": { "$gte": { "$date": "2027-01-04T00:00:00Z" }, "$lt": { "$date": "2027-01-05T00:00:00Z" } } }""", "ix_period")]
    [InlineData("occupancy_hour", """{ "slotId": { "$in": [ { "$binary": { "base64": "AAAAAAAAAAAAAAAAAAAAAA==", "subType": "04" } } ] }, "periodStart": { "$gte": { "$date": "2027-01-04T00:00:00Z" } } }""", "ix_slot_period")]
    [InlineData("audit_entries", """{ "entityId": { "$binary": { "base64": "AAAAAAAAAAAAAAAAAAAAAA==", "subType": "04" } } }""", "ix_audit_entity")]
    public async Task Find_HotQuery_UsesItsIndex(string collection, string filter, string index)
    {
        var plan = await ExplainAsync(new BsonDocument { { "find", collection }, { "filter", BsonDocument.Parse(filter) } });

        Assert.Contains("IXSCAN", plan, StringComparison.Ordinal);
        Assert.Contains($"\"indexName\" : \"{index}\"", plan, StringComparison.Ordinal);
        Assert.DoesNotContain("COLLSCAN", plan, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Find_PartialUniqueIndexes_ServeTheQueriesThatStateTheirFilter()
    {
        var open = new BsonDocument { { "status", "Open" }, { "slotId", Id } };
        var active = new BsonDocument { { "status", "Active" }, { "slotId", Id } };

        var sessions = await ExplainAsync(new BsonDocument { { "find", "sessions" }, { "filter", open } });
        var vehicles = await ExplainAsync(new BsonDocument { { "find", "sessions" }, { "filter", new BsonDocument { { "status", "Open" }, { "vehicleId", Id } } } });
        var sensors = await ExplainAsync(new BsonDocument { { "find", "sensors" }, { "filter", active } });

        Assert.Contains("\"indexName\" : \"uq_sessions_open_slot\"", sessions, StringComparison.Ordinal);
        Assert.Contains("\"indexName\" : \"uq_sessions_open_vehicle\"", vehicles, StringComparison.Ordinal);
        Assert.Contains("\"indexName\" : \"uq_sensors_active_slot\"", sensors, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GeoNear_Parks_UsesThe2dsphereIndex()
    {
        var pipeline = new BsonArray
        {
            new BsonDocument("$geoNear", new BsonDocument
            {
                { "near", new BsonDocument { { "type", "Point" }, { "coordinates", new BsonArray { -9.1366, 38.7107 } } } },
                { "key", "location" },
                { "distanceField", "distance" },
                { "maxDistance", 1000 },
                { "spherical", true },
            }),
        };

        var plan = await ExplainAsync(new BsonDocument { { "aggregate", "parks" }, { "pipeline", pipeline }, { "cursor", new BsonDocument() } });

        Assert.Contains("GEO_NEAR_2DSPHERE", plan, StringComparison.Ordinal);
        Assert.Contains("\"indexName\" : \"ix_parks_location\"", plan, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("occupancy_hour", true)]
    [InlineData("occupancy_day", true)]
    [InlineData("occupancy_week", false)]
    [InlineData("occupancy_month", false)]
    public async Task Schema_OccupancySummaries_HaveASlotIndexOnlyWhereTheRollUpReadsBySlot(string collection, bool expected)
    {
        var indexes = await (await database.Collection(collection).Indexes.ListAsync(Ct)).ToListAsync(Ct);

        var names = indexes.Select(index => index["name"].AsString).ToList();

        Assert.Contains("ix_period", names);
        Assert.Equal(expected, names.Contains("ix_slot_period"));
    }

    private async Task<string> ExplainAsync(BsonDocument command)
    {
        var result = await database.Database.RunCommandAsync<BsonDocument>(
            new BsonDocument { { "explain", command }, { "verbosity", "queryPlanner" } }, cancellationToken: Ct);
        return result.ToJson();
    }
}
