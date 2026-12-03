using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using Parking.Application.Analytics;
using Parking.Infrastructure.Mongo;
using Parking.Infrastructure.Mongo.Analytics;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Analytics;

/// <summary>The aggregation's reads: their plans (mongodb.md: every new query states and tests its index) and their results.</summary>
[Trait("Category", "Integration")]
public sealed class MongoOccupancyHistoryTests(PostgresFixture postgres, MongoFixture mongo, RedisFixture redis)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Explain_AggregationQueries_UseTheStatedIndexes()
    {
        var now = new DateTimeOffset(2027, 4, 1, 2, 30, 0, TimeSpan.Zero);
        await using var world = await AggregationWorld.CreateAsync(postgres, mongo, redis, now);
        var database = mongo.Client.GetDatabase(world.MongoDatabase);
        await world.Services.GetRequiredService<MongoIndexInitializer>().InitializeAsync(Ct);
        Guid[] slots = [Guid.CreateVersion7(), Guid.CreateVersion7()];
        foreach (var slot in slots)
        {
            for (var minute = 0; minute < 50; minute++)
            {
                await world.AppendAsync(Guid.CreateVersion7(), Guid.CreateVersion7(), slot, "occupied", now.AddMinutes(-minute));
            }
        }

        var received = await ExplainAggregateAsync(database, MongoOccupancyHistory.ReceivedSincePipeline(now.UtcDateTime, now.UtcDateTime, null));
        var latest = await ExplainAggregateAsync(database, MongoOccupancyHistory.LatestBeforePipeline(slots, now.UtcDateTime));
        var between = (await database.RunCommandAsync<BsonDocument>(
            new BsonDocument
            {
                {
                    "explain", new BsonDocument
                    {
                        { "find", "occupancy_events" },
                        { "filter", MongoOccupancyHistory.BetweenFilter(slots, now.AddHours(-1).UtcDateTime, now.UtcDateTime) },
                    }
                },
                { "verbosity", "queryPlanner" },
            },
            cancellationToken: Ct))["queryPlanner"]["winningPlan"].ToJson();

        // The second query of LatestBeforeAsync: one (slot, instant) branch per slot.
        var branches = slots.Select(slot => (
            (BsonValue)new BsonBinaryData(slot, GuidRepresentation.Standard), (BsonValue)new BsonDateTime(now.UtcDateTime))).ToList();
        var atLatest = (await database.RunCommandAsync<BsonDocument>(
            new BsonDocument
            {
                { "explain", new BsonDocument { { "find", "occupancy_events" }, { "filter", MongoOccupancyHistory.AtInstantsFilter(branches) } } },
                { "verbosity", "queryPlanner" },
            },
            cancellationToken: Ct))["queryPlanner"]["winningPlan"].ToJson();

        AssertPlan(atLatest, "ix_slot_occurred_desc");
        Assert.DoesNotContain("\"indexName\" : \"ix_park_occurred\"", atLatest, StringComparison.Ordinal);
        // The lifecycle's selection: one branch per slot, older than its anchor.
        var selection = (await database.RunCommandAsync<BsonDocument>(
            new BsonDocument
            {
                {
                    "explain", new BsonDocument
                    {
                        { "find", "occupancy_events" },
                        { "filter", Parking.Infrastructure.Mongo.Archive.MongoArchivableEvents.SelectFilter(branches, now.UtcDateTime) },
                        { "hint", Parking.Infrastructure.Mongo.Archive.MongoArchivableEvents.SelectIndex },
                    }
                },
                { "verbosity", "queryPlanner" },
            },
            cancellationToken: Ct))["queryPlanner"]["winningPlan"].ToJson();

        AssertPlan(selection, "ix_slot_occurred_desc");
        // The index name alone would also fit a read of the whole index: one bounded scan per slot.
        Assert.Equal(slots.Length, selection.Split("\"IXSCAN\"").Length - 1);
        Assert.DoesNotContain("MinKey", selection, StringComparison.Ordinal);
        Assert.DoesNotContain("ttl_expire_at", selection, StringComparison.Ordinal);
        Assert.DoesNotContain("\"indexName\" : \"ix_received\"", selection, StringComparison.Ordinal);
        AssertPlan(received, "ix_received");
        AssertPlan(latest, "ix_slot_occurred_desc");
        // One index seek per slot, not a read of its whole history.
        Assert.Contains("DISTINCT_SCAN", latest, StringComparison.Ordinal);
        AssertPlan(between, "ix_slot_occurred_desc");
    }

    [Fact]
    public async Task BetweenAsync_MoreEventsThanOneCursorBatch_ReturnsEveryEvent()
    {
        var now = new DateTimeOffset(2027, 4, 1, 2, 30, 0, TimeSpan.Zero);
        await using var world = await AggregationWorld.CreateAsync(postgres, mongo, redis, now);
        var slot = Guid.CreateVersion7();
        // The first batch of a find holds 101 documents: these take more than one.
        var expected = Enumerable.Range(0, 250)
            .Select(i => new SlotStateEvent(slot, Guid.CreateVersion7(), i % 2 == 0, now.AddSeconds(i - 300)))
            .ToList();
        foreach (var e in expected)
        {
            await world.AppendAsync(Guid.CreateVersion7(), Guid.CreateVersion7(), slot, e.Occupied ? "occupied" : "free", e.OccurredAt, e.EventId);
        }

        var read = await world.Services.GetRequiredService<IOccupancyHistory>().BetweenAsync([slot], now.AddHours(-1), now, Ct);

        Assert.Equal(expected, read.OrderBy(e => e.OccurredAt));
    }

    private static async Task<string> ExplainAggregateAsync(MongoDB.Driver.IMongoDatabase database, BsonDocument[] pipeline)
    {
        var explain = await database.RunCommandAsync<BsonDocument>(
            new BsonDocument
            {
                {
                    "explain", new BsonDocument
                    {
                        { "aggregate", "occupancy_events" },
                        { "pipeline", new BsonArray(pipeline) },
                        { "cursor", new BsonDocument() },
                    }
                },
                { "verbosity", "queryPlanner" },
            },
            cancellationToken: Ct);

        // The rejected plans are not what runs.
        return string.Join(' ', Winning(explain));
    }

    private static IEnumerable<string> Winning(BsonValue value) => value switch
    {
        BsonDocument document => document.SelectMany(element =>
            element.Name == "winningPlan" ? [element.Value.ToJson()] : Winning(element.Value)),
        BsonArray array => array.SelectMany(Winning),
        _ => [],
    };

    private static void AssertPlan(string plan, string index)
    {
        Assert.Contains($"\"indexName\" : \"{index}\"", plan, StringComparison.Ordinal);
        Assert.DoesNotContain("COLLSCAN", plan, StringComparison.Ordinal);
    }
}
