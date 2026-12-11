using MongoDB.Bson;
using MongoDB.Driver;

namespace Parking.Infrastructure.Mongo.Monolithic;

/// <summary>
/// The indexes of V-MG's own collections, created once per process and idempotently. The unique ones are
/// rules of the domain, so a commit waits for them (<see cref="MongoUnitOfWork"/>).
/// </summary>
internal sealed class MonolithicSchema(IMongoDatabase database) : IDisposable
{
    public const string SlotParkCode = "uq_slots_park_code";
    public const string SensorActiveSlot = "uq_sensors_active_slot";
    public const string SessionOpenSlot = "uq_sessions_open_slot";
    public const string SessionOpenVehicle = "uq_sessions_open_vehicle";
    public const string PaymentSession = "uq_payments_session";

    private readonly SemaphoreSlim gate = new(1, 1);
    private volatile bool ready;

    public async Task EnsureAsync(CancellationToken cancellationToken)
    {
        if (ready)
        {
            return;
        }

        await gate.WaitAsync(cancellationToken);
        try
        {
            if (!ready)
            {
                await CreateAllAsync(cancellationToken);
                ready = true;
            }
        }
        finally
        {
            gate.Release();
        }
    }

    public void Dispose() => gate.Dispose();

    private async Task CreateAllAsync(CancellationToken cancellationToken)
    {
        var keys = Builders<BsonDocument>.IndexKeys;
        var open = new BsonDocument("status", "Open");
        await CreateAsync(MonolithicCollections.Parks, cancellationToken,
            new(keys.Geo2DSphere("location"), new CreateIndexOptions { Name = "ix_parks_location" }),
            new(keys.Ascending("zoneId"), new CreateIndexOptions { Name = "ix_parks_zone" }),
            new(keys.Ascending("operatorId"), new CreateIndexOptions { Name = "ix_parks_operator" }));
        await CreateAsync(MonolithicCollections.Slots, cancellationToken,
            new CreateIndexModel<BsonDocument>(keys.Ascending("parkId").Ascending("code"), new CreateIndexOptions { Name = SlotParkCode, Unique = true }));
        await CreateAsync(MonolithicCollections.Sensors, cancellationToken,
            new(keys.Ascending("slotId"), new CreateIndexOptions<BsonDocument>
            {
                Name = SensorActiveSlot,
                Unique = true,
                PartialFilterExpression = new BsonDocument("status", "Active"),
            }),
            new(keys.Ascending("slotId").Ascending("_id"), new CreateIndexOptions { Name = "ix_sensors_slot" }));
        await CreateAsync(MonolithicCollections.Tariffs, cancellationToken,
            new CreateIndexModel<BsonDocument>(keys.Ascending("zoneId").Ascending("validFrom"), new CreateIndexOptions { Name = "ix_tariffs_zone_from" }));
        await CreateAsync(MonolithicCollections.Sessions, cancellationToken,
            new(keys.Ascending("slotId"), new CreateIndexOptions<BsonDocument>
            {
                Name = SessionOpenSlot,
                Unique = true,
                PartialFilterExpression = open,
            }),
            new(keys.Ascending("vehicleId"), new CreateIndexOptions<BsonDocument>
            {
                Name = SessionOpenVehicle,
                Unique = true,
                PartialFilterExpression = open,
            }));
        await CreateAsync(MonolithicCollections.Payments, cancellationToken,
            new CreateIndexModel<BsonDocument>(keys.Ascending("sessionId"), new CreateIndexOptions { Name = PaymentSession, Unique = true }));
        await CreateAsync(MonolithicCollections.Vehicles, cancellationToken,
            new(keys.Ascending("userId"), new CreateIndexOptions { Name = "ix_vehicles_user" }),
            new(keys.Ascending("plateIndex"), new CreateIndexOptions { Name = "ix_vehicles_plate_index" }));
        foreach (var level in new[] { "hour", "day", "week", "month" })
        {
            // Reports read by period. The roll-up reads the slots of a chunk only from hour (for the day) and
            // from day (for the week and the month), as in V-PG (54a): week and month get no slot index.
            var byPeriod = new CreateIndexModel<BsonDocument>(keys.Ascending("periodStart"), new CreateIndexOptions { Name = "ix_period" });
            var occupancy = level is "hour" or "day"
                ? new[] { byPeriod, new(keys.Ascending("slotId").Ascending("periodStart"), new CreateIndexOptions { Name = "ix_slot_period" }) }
                : [byPeriod];
            await CreateAsync(MonolithicCollections.Occupancy(level), cancellationToken, occupancy);
            await CreateAsync(MonolithicCollections.Revenue(level), cancellationToken, byPeriod);
        }

        await CreateAsync(MonolithicCollections.AuditEntries, cancellationToken,
            new CreateIndexModel<BsonDocument>(keys.Ascending("entityId"), new CreateIndexOptions { Name = "ix_audit_entity" }));
    }

    private async Task CreateAsync(string collection, CancellationToken cancellationToken, params CreateIndexModel<BsonDocument>[] indexes) =>
        await database.GetCollection<BsonDocument>(collection).Indexes.CreateManyAsync(indexes, cancellationToken);
}
