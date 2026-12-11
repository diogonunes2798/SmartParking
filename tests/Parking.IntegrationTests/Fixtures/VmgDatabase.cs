using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;
using Parking.Infrastructure.Mongo;

namespace Parking.IntegrationTests.Fixtures;

/// <summary>A database of V-MG on the assembly's replica set, read as its administrator.</summary>
public sealed class VmgDatabase : ITestDatabase, IAsyncDisposable
{
    private readonly ServiceProvider services;
    private readonly HashSet<Guid> failing = [];

    /// <param name="mongo">The replica set.</param>
    /// <param name="writeConcern">Another <c>w</c> than majority, to make a commit that cannot be confirmed.</param>
    public VmgDatabase(MongoFixture mongo, string? writeConcern = null)
    {
        ArgumentNullException.ThrowIfNull(mongo);
        Name = $"vmg_{Guid.NewGuid():n}";
        Database = mongo.Client.GetDatabase(Name);
        services = new ServiceCollection()
            .AddLogging()
            .AddSingleton(new MongoSettings
            {
                Database = Name,
                WriteConcern = writeConcern is null ? new MongoWriteConcernSettings() : new MongoWriteConcernSettings { W = writeConcern },
            })
            .AddMongoInfrastructure(mongo.ConnectionString, readinessTag: "ready", checkTimeout: TimeSpan.FromSeconds(3))
            .AddMongoMonolithicCommands()
            .AddMongoMonolithicIngestion()
            .AddMongoMonolithicAvailability()
            .AddMongoMonolithicAnalytics()
            .BuildServiceProvider();
    }

    public string Name { get; }

    public IMongoDatabase Database { get; }

    public IServiceProvider Services => services;

    public AsyncServiceScope CreateScope() => services.CreateAsyncScope();

    public async ValueTask DisposeAsync() => await services.DisposeAsync();

    public IMongoCollection<BsonDocument> Collection(string name) => Database.GetCollection<BsonDocument>(name);

    // MongoDB has no triggers: a validator that refuses the payment of the listed sessions fails the commit.
    public Task FailPaymentsOfAsync(Guid sessionId, CancellationToken ct)
    {
        failing.Add(sessionId);
        return ValidatePaymentsAsync(ct);
    }

    public Task StopFailingPaymentsOfAsync(Guid sessionId, CancellationToken ct)
    {
        failing.Remove(sessionId);
        return ValidatePaymentsAsync(ct);
    }

    /// <summary>Refuses every write of a collection that does not match <paramref name="validator"/>; empty accepts all.</summary>
    public async Task ValidateAsync(string collection, BsonDocument validator, CancellationToken ct)
    {
        var names = await (await Database.ListCollectionNamesAsync(cancellationToken: ct)).ToListAsync(ct);
        if (!names.Contains(collection))
        {
            await Database.CreateCollectionAsync(collection, cancellationToken: ct);
        }

        await Database.RunCommandAsync<BsonDocument>(new BsonDocument { { "collMod", collection }, { "validator", validator } }, cancellationToken: ct);
    }

    public async Task<List<string>> AuditActionsAsync(Guid entityId, CancellationToken ct)
    {
        var entries = await Collection("audit_entries").Find(By("entityId", entityId)).ToListAsync(ct);
        return
        [
            .. entries
                .OrderBy(entry => entry["occurredAt"].ToUniversalTime())
                .ThenBy(entry => entry["data"] is BsonDocument data ? data.GetValue("version", -1L).ToInt64() : -1L)
                .ThenBy(entry => Id(entry["_id"]).ToString(), StringComparer.Ordinal)
                .Select(entry => $"{entry["action"].AsString}:{entry["entityType"].AsString}:{(entry["actorId"].IsBsonNull ? "false" : "true")}"),
        ];
    }

    public Task<long> AuditCountAsync(Guid entityId, string action, CancellationToken ct)
    {
        var filter = By("entityId", entityId);
        filter.Add("action", action);
        return Collection("audit_entries").CountDocumentsAsync(filter, cancellationToken: ct);
    }

    // V-MG keeps no outbox (Q1): whatever would be there is counted, and there is nothing to read.
    public async Task<List<string>> OutboxTypesAsync(Guid sessionId, CancellationToken ct) =>
        [.. (await Collection("outbox").Find(FilterDefinition<BsonDocument>.Empty).ToListAsync(ct)).Select(message => message["type"].AsString)];

    public Task<JsonElement> OutboxPayloadAsync(Guid sessionId, string type, CancellationToken ct) =>
        throw new NotSupportedException("V-MG has no outbox.");

    public Task<List<(string Type, JsonElement Payload)>> OutboxForAsync(string idProperty, Guid entityId, CancellationToken ct) =>
        throw new NotSupportedException("V-MG has no outbox.");

    public Task<long> OutboxRowsAsync(CancellationToken ct) =>
        Collection("outbox").CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty, cancellationToken: ct);

    public Task<long> PaymentsAsync(Guid sessionId, CancellationToken ct) =>
        Collection("payments").CountDocumentsAsync(By("sessionId", sessionId), cancellationToken: ct);

    public async Task<long> RevenuePaymentsAsync(Guid slotId, CancellationToken ct) =>
        (await Collection("revenue_month").Find(By("slotId", slotId)).ToListAsync(ct)).Sum(row => row["payments"].ToInt64());

    public async Task<string?> RevenueOfAsync(Guid slotId, CancellationToken ct) =>
        await Collection("revenue_month").Find(By("slotId", slotId)).FirstOrDefaultAsync(ct) is { } row
            ? string.Create(CultureInfo.InvariantCulture, $"{Id(row["parkId"])}|{Id(row["zoneId"])}|{row["vehicleType"].AsString}|{Decimal128.ToDecimal(row["amount"].AsDecimal128)}")
            : null;

    public async Task<string?> SessionTokenAsync(Guid sessionId, CancellationToken ct) =>
        (await Collection("sessions").Find(By("_id", sessionId)).FirstOrDefaultAsync(ct))?["_rev"].ToString();

    public async Task<string?> SessionStateAsync(Guid sessionId, CancellationToken ct) =>
        await Collection("sessions").Find(By("_id", sessionId)).FirstOrDefaultAsync(ct) is { } session
            ? $"{session["status"].AsString}|{Text(session["endedAt"])}|{Text(session["amount"])}"
            : null;

    public Task SeedOccupancyAsync(
        string level, DateTimeOffset period, Guid slot, Guid park, Guid zone, string vehicleType,
        decimal occupied, decimal available, int transitions, CancellationToken ct) =>
        SeedAsync($"occupancy_{level}", period, slot, park, zone, vehicleType, new BsonDocument
        {
            { "occupiedSeconds", new Decimal128(occupied) },
            { "availableSeconds", new Decimal128(available) },
            { "transitions", transitions },
        }, ct);

    public Task SeedRevenueAsync(
        string level, DateTimeOffset period, Guid slot, Guid park, Guid zone, string vehicleType,
        decimal amount, long payments, CancellationToken ct) =>
        SeedAsync($"revenue_{level}", period, slot, park, zone, vehicleType, new BsonDocument
        {
            { "amount", new Decimal128(amount) },
            { "payments", payments },
        }, ct);

    public Task SeedAggregationStateAsync(DateTimeOffset from, DateTimeOffset until, CancellationToken ct) =>
        Collection("aggregation_state").UpdateOneAsync(
            new BsonDocument("_id", 1),
            new BsonDocument("$set", new BsonDocument
            {
                { "aggregatedFrom", from.UtcDateTime },
                { "aggregatedUntil", until.UtcDateTime },
                { "receivedWatermark", until.UtcDateTime },
            }),
            new UpdateOptions { IsUpsert = true },
            ct);

    private static BsonDocument By(string element, Guid id) => new(element, new BsonBinaryData(id, GuidRepresentation.Standard));

    private static Guid Id(BsonValue value) => value.AsBsonBinaryData.ToGuid(GuidRepresentation.Standard);

    private static string Text(BsonValue value) => value switch
    {
        BsonNull => string.Empty,
        BsonDecimal128 number => Decimal128.ToDecimal(number.Value).ToString(CultureInfo.InvariantCulture),
        _ => value.ToString()!,
    };

    private Task ValidatePaymentsAsync(CancellationToken ct) =>
        ValidateAsync(
            "payments",
            failing.Count == 0
                ? []
                : new BsonDocument("sessionId", new BsonDocument("$nin", new BsonArray(failing.Select(id => new BsonBinaryData(id, GuidRepresentation.Standard))))),
            ct);

    private Task SeedAsync(
        string collection, DateTimeOffset period, Guid slot, Guid park, Guid zone, string vehicleType, BsonDocument values, CancellationToken ct)
    {
        var key = new BsonDocument
        {
            { "periodStart", period.UtcDateTime },
            { "slotId", new BsonBinaryData(slot, GuidRepresentation.Standard) },
            { "parkId", new BsonBinaryData(park, GuidRepresentation.Standard) },
            { "zoneId", new BsonBinaryData(zone, GuidRepresentation.Standard) },
            { "vehicleType", vehicleType },
        };
        var document = new BsonDocument("_id", key).Merge(key).Merge(values);
        return Collection(collection).InsertOneAsync(document, cancellationToken: ct);
    }
}
