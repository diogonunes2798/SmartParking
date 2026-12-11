using MongoDB.Bson;
using MongoDB.Driver;

namespace Parking.IntegrationTests.Analytics;

/// <summary>V-MG: the summary collections.</summary>
internal sealed class MongoAnalyticsProbe(IMongoDatabase database) : IAnalyticsProbe
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async Task<List<(DateTimeOffset Period, decimal Occupied, decimal Available, int Transitions)>> RowsAsync(string level, Guid slotId) =>
    [
        .. (await SlotRowsAsync(level, slotId)).Select(row => (
            Instant(row["periodStart"]), Number(row["occupiedSeconds"]), Number(row["availableSeconds"]), row["transitions"].ToInt32())),
    ];

    // MongoDB stores no rate: the reports divide the sums, and so does this, as PostgreSQL rounds.
    public async Task<List<decimal>> RatesAsync(string level, Guid slotId) =>
    [
        .. (await SlotRowsAsync(level, slotId)).Select(row =>
            Math.Round(Number(row["occupiedSeconds"]) / Number(row["availableSeconds"]), 6, MidpointRounding.AwayFromZero)),
    ];

    public async Task<List<string>> DumpAsync()
    {
        var dump = new List<string>();
        foreach (var level in new[] { "hour", "day", "week", "month" })
        {
            var rows = await Collection($"occupancy_{level}")
                .Find(FilterDefinition<BsonDocument>.Empty)
                .Sort(Builders<BsonDocument>.Sort.Ascending("periodStart").Ascending("slotId"))
                .ToListAsync(Ct);
            dump.AddRange(rows.Select(row => $"{level} {row.ToJson()}"));
        }

        return dump;
    }

    public async Task<(Guid ParkId, Guid ZoneId, string VehicleType)> DimensionsAsync(string level, Guid slotId)
    {
        var dimensions = (await SlotRowsAsync(level, slotId))
            .Select(row => (Id(row["parkId"]), Id(row["zoneId"]), row["vehicleType"].AsString))
            .Distinct()
            .ToList();
        return Assert.Single(dimensions);
    }

    public Task MoveSlotAsync(Guid slotId, Guid parkId, string vehicleType) =>
        Collection("slots").UpdateOneAsync(
            new BsonDocument("_id", Uuid(slotId)),
            new BsonDocument("$set", new BsonDocument { { "parkId", Uuid(parkId) }, { "vehicleType", vehicleType } }),
            cancellationToken: Ct);

    public Task SetAggregatedUntilAsync(DateTimeOffset instant) => SetStateAsync("aggregatedUntil", instant);

    public Task SetArchivedBeforeAsync(DateTimeOffset instant) => SetStateAsync("archivedBefore", instant);

    public async Task<DateTimeOffset?> ArchivedBeforeAsync()
    {
        var state = await Collection("aggregation_state").Find(FilterDefinition<BsonDocument>.Empty).FirstOrDefaultAsync(Ct);
        return state is not null && state.TryGetValue("archivedBefore", out var archived) && !archived.IsBsonNull ? Instant(archived) : null;
    }

    public async Task<List<(Guid Id, string State, string File, int Count, string Sha256)>> BatchesAsync()
    {
        var batches = await Collection("archive_batches").Find(FilterDefinition<BsonDocument>.Empty).ToListAsync(Ct);
        return
        [
            .. batches.Select(batch => (
                    Id(batch["_id"]), batch["state"].AsString, batch["fileName"].AsString, batch["documentCount"].ToInt32(), batch["sha256"].AsString))
                .OrderBy(batch => batch.Item1.ToString(), StringComparer.Ordinal),
        ];
    }

    private static DateTimeOffset Instant(BsonValue value) => new(value.ToUniversalTime(), TimeSpan.Zero);

    private static decimal Number(BsonValue value) => Decimal128.ToDecimal(value.ToDecimal128());

    private static BsonBinaryData Uuid(Guid value) => new(value, GuidRepresentation.Standard);

    private static Guid Id(BsonValue value) => value.AsBsonBinaryData.ToGuid(GuidRepresentation.Standard);

    private IMongoCollection<BsonDocument> Collection(string name) => database.GetCollection<BsonDocument>(name);

    private Task<List<BsonDocument>> SlotRowsAsync(string level, Guid slotId) =>
        Collection($"occupancy_{level}")
            .Find(new BsonDocument("slotId", Uuid(slotId)))
            .Sort(Builders<BsonDocument>.Sort.Ascending("periodStart"))
            .ToListAsync(Ct);

    private async Task SetStateAsync(string element, DateTimeOffset instant) =>
        await
 Collection("aggregation_state").UpdateOneAsync(
            new BsonDocument("_id", 1), new BsonDocument("$set", new BsonDocument(element, instant.UtcDateTime)), cancellationToken: Ct);
}
