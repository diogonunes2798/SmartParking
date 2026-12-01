extern alias workers;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Parking.IntegrationTests.Fixtures;
using Parking.IntegrationTests.Redis;
using workers::Parking.Workers.Composition;

namespace Parking.IntegrationTests.DomainProjection;

/// <summary>
/// G2 (spec section 12) with the Workers host really running (the carry-over of F2-PUBLISHER): the
/// publisher is stopped while messages are written, then the host restarts, and every message is
/// published, applied by the configuration projector, recorded in the inbox and cleaned from the
/// outbox, with none lost. The host gets its own PostgreSQL and MongoDB databases and stream keys:
/// all its services run, including the occupancy republisher and the reconciler.
/// </summary>
[Collection(DomainProjectionDefinition.Name)]
[Trait("Category", "Integration")]
public sealed class ServiceHostTests(PostgresFixture postgres, MongoFixture mongo, RedisFixture redis, DomainDatabase database)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("Scenario", "G2")]
    public async Task Host_PublisherStoppedWithMessagesPending_PublishesEveryMessageAfterRestart()
    {
        await using var world = await DomainWorld.CreateAsync(postgres, mongo, redis, database, new()
        {
            ["Outbox:PollInterval"] = "00:00:00.200",
            ["OutboxReconciler:Interval"] = "00:00:00.500",
            ["OutboxReconciler:Age"] = "00:00:01",
            ["DomainProjection:PollInterval"] = "00:00:00.050",
        });

        // The host runs once and stops: the publisher is down while the commands below commit.
        using (var first = BuildHost(world))
        {
            await first.StartAsync(Ct);
            await first.StopAsync(Ct);
        }

        var now = world.Clock.GetUtcNow();
        var parks = Enumerable.Range(0, 5).Select(_ => (ParkId: Guid.CreateVersion7(), ZoneId: Guid.CreateVersion7())).ToArray();
        var changes = new List<Parking.Application.Messaging.OutboxEvent>();
        foreach (var (parkId, zoneId) in parks)
        {
            changes.Add(DomainWorld.Park(parkId, 1, zoneId, now));
            changes.AddRange(Enumerable.Range(0, 3).Select(_ => DomainWorld.Slot(Guid.CreateVersion7(), parkId, zoneId, 1, true, now)));
        }

        await world.EnqueueAsync(Ct, [.. changes]);
        var expected = changes.Select(change => change.EventId).ToList();
        Assert.Equal(20, expected.Count);
        Assert.Equivalent(expected, await world.OutboxIdsAsync(Ct));
        Assert.Equal(0, await world.Redis.StreamLengthAsync(world.DomainStream));

        using var second = BuildHost(world);
        await second.StartAsync(Ct);
        try
        {
            await WaitAsync(async () => (await world.InboxAsync("configuration", Ct)).Count == expected.Count && (await world.OutboxIdsAsync(Ct)).Count == 0);
        }
        finally
        {
            await second.StopAsync(Ct);
        }

        Assert.Equivalent(expected, await world.InboxAsync("configuration", Ct));
        var published = (await world.Redis.StreamRangeAsync(world.DomainStream)).Select(e => Guid.Parse(e["messageId"].ToString())).Distinct();
        Assert.Equivalent(expected, published);
        foreach (var (parkId, zoneId) in parks)
        {
            Assert.Equal(zoneId.ToString(), (await world.Redis.HashGetAsync($"park:{parkId}", "zoneId")).ToString());
            Assert.Equal(3, await RedisState.FreeAsync(world.Redis, "park", parkId, "Car"));
            Assert.Equal(3, await RedisState.FreeAsync(world.Redis, "zone", zoneId, "Car"));
        }

        Assert.Empty(await world.OutboxIdsAsync(Ct));
    }

    private static IHost BuildHost(DomainWorld world)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { Args = [], DisableDefaults = true });
        builder.Configuration.AddConfiguration(world.Configuration);
        builder.Services.AddLogging();
        builder.Services.AddWorkers(builder.Configuration);
        return builder.Build();
    }

    private static async Task WaitAsync(Func<Task<bool>> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(60);
        while (!await condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "The host did not deliver every message within 60 s.");
            await Task.Delay(200, Ct);
        }
    }
}
