extern alias simulator;

using MongoDB.Bson;
using MongoDB.Driver;
using Parking.IntegrationTests.Fixtures;
using Parking.IntegrationTests.Projection;
using simulator::Parking.Simulator.Generation;
using simulator::Parking.Simulator.Sending;

namespace Parking.IntegrationTests.Simulator;

/// <summary>The <c>seed</c> command's work through the real API (F4-J1).</summary>
[Trait("Category", "Integration")]
public sealed class HistorySeederTests(PostgresFixture postgres, MongoFixture mongo, RedisFixture redis)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Run_PastWindow_StoresEveryEventWithItsInstant()
    {
        await using var world = new ProjectionWorld(postgres, mongo, redis);
        using var api = world.Api.CreateClient();
        var start = new DateTimeOffset(DateTimeOffset.UtcNow.UtcDateTime.Date, TimeSpan.Zero).AddDays(-125);
        var options = new HistoryOptions(Seed: 7, start, Days: 5, Slots: 3, EventsPerSlotPerDay: 4);

        var result = await Seeder(world, api).RunAsync(options, concurrency: 4, Ct);

        Assert.True(result.Failures.Count == 0, string.Join(Environment.NewLine, result.Failures));
        Assert.Equal((3, result.Sent, 0, 0), (result.Slots, result.Accepted, result.Duplicates, result.Failed));
        Assert.True(result.Sent > 40, $"{result.Sent} events");
        var stored = await world.Events.Find(new BsonDocument()).ToListAsync(Ct);
        Assert.Equal(result.Sent, stored.Count);
        Assert.All(stored, e => Assert.InRange(e["occurredAt"].ToUniversalTime(), start.UtcDateTime, options.End.UtcDateTime));
        Assert.Equal(3, stored.Select(e => e["slotId"]).Distinct().Count());
    }

    [Fact]
    public async Task Run_ApiRejectsTheEvents_CountsEveryFailure()
    {
        await using var world = new ProjectionWorld(postgres, mongo, redis);
        using var api = world.Api.CreateClient();
        // In the future: the API rejects them all.
        var options = new HistoryOptions(Seed: 7, DateTimeOffset.UtcNow.AddDays(10), Days: 2, Slots: 2, EventsPerSlotPerDay: 3);

        var result = await Seeder(world, api).RunAsync(options, concurrency: 4, Ct);

        Assert.True(result.Sent > 0);
        Assert.Equal((0, result.Sent), (result.Accepted, result.Failed));
        Assert.NotEmpty(result.Failures);
    }

    private static HistorySeeder Seeder(ProjectionWorld world, HttpClient api) =>
        new(api, new IssuerTokens(world.Factory.Tokens.SigningKey, TimeProvider.System), TimeProvider.System);
}
