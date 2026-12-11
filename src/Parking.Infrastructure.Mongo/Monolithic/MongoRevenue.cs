using MongoDB.Bson;
using MongoDB.Driver;
using Parking.Application.Analytics;

namespace Parking.Infrastructure.Mongo.Monolithic;

/// <summary>
/// V-MG: <c>revenue_{hour,day,week,month}</c>, one document per period, slot, park, zone and vehicle type,
/// incremented in the command's transaction (Q1). Buckets are cut in UTC and a week starts on Monday.
/// </summary>
internal static class MongoRevenue
{
    public static async Task AddAsync(
        IMongoDatabase database, IClientSessionHandle session, IReadOnlyList<RevenueEntry> entries, CancellationToken cancellationToken)
    {
        foreach (var level in new[] { "hour", "day", "week", "month" })
        {
            var collection = database.GetCollection<BsonDocument>(MonolithicCollections.Revenue(level));
            foreach (var entry in entries)
            {
                var key = new BsonDocument
                {
                    { "periodStart", Truncate(level, entry.PaidAt) },
                    { "slotId", MongoFilters.Uuid(entry.SlotId) },
                    { "parkId", MongoFilters.Uuid(entry.ParkId) },
                    { "zoneId", MongoFilters.Uuid(entry.ZoneId) },
                    { "vehicleType", entry.VehicleType.ToString() },
                };
                await collection.UpdateOneAsync(
                    session,
                    // The key as _id, which is unique without an index of its own.
                    new BsonDocument("_id", key),
                    new BsonDocument
                    {
                        { "$inc", new BsonDocument { { "amount", new Decimal128(entry.Amount) }, { "payments", 1L } } },
                        { "$setOnInsert", key },
                    },
                    new UpdateOptions { IsUpsert = true },
                    cancellationToken);
            }
        }
    }

    private static DateTime Truncate(string level, DateTimeOffset instant)
    {
        var utc = instant.UtcDateTime;
        var day = DateTime.SpecifyKind(utc.Date, DateTimeKind.Utc);
        return level switch
        {
            "hour" => day.AddHours(utc.Hour),
            "day" => day,
            "week" => day.AddDays(-(((int)day.DayOfWeek + 6) % 7)),
            _ => new DateTime(utc.Year, utc.Month, 1, 0, 0, 0, DateTimeKind.Utc),
        };
    }
}
