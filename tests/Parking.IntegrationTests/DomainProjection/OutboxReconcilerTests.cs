using Microsoft.Extensions.DependencyInjection;
using Parking.Application.Messaging;
using Parking.Application.Republishing;
using Parking.IntegrationTests.Fixtures;
using Parking.IntegrationTests.Postgres.Repositories;
using StackExchange.Redis;

namespace Parking.IntegrationTests.DomainProjection;

/// <summary>
/// The outbox reconciler (spec section 7.2, step 4; Q10; F3-DOMAIN): messages published more than
/// <c>OutboxReconciler:Age</c> ago that some consumer of the explicit set has not recorded in the
/// inbox are published again, in bounded batches; the outbox is cleaned only after every consumer
/// recorded the message. The tests share one PostgreSQL database, so they run one after another
/// (one class), and each uses its own stream.
/// </summary>
[Collection(DomainProjectionDefinition.Name)]
[Trait("Category", "Integration")]
public sealed class OutboxReconcilerTests(PostgresFixture postgres, MongoFixture mongo, RedisFixture redis, DomainDatabase database)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Reconcile_PublishedMessageLostFromTheStream_IsRepublishedConsumedAndThenCleaned()
    {
        await using var world = await EmptyWorldAsync();
        var probe = Probe(world);
        await world.EnqueueAsync(Ct, probe);
        await world.PublishAsync(Ct);
        await world.Redis.KeyDeleteAsync(world.DomainStream);
        world.Clock.Advance(TimeSpan.FromSeconds(61));

        var round = await world.Reconciler.ReconcileAsync(Ct);
        await world.DrainProjectorAsync(Ct);
        var cleanup = await world.Reconciler.ReconcileAsync(Ct);

        Assert.Equal(1, round.Republished);
        Assert.Equal(0, round.Deleted);
        Assert.Equal([probe.EventId], await world.InboxAsync("configuration", Ct));
        Assert.Equal(0, cleanup.Republished);
        Assert.Equal(1, cleanup.Deleted);
        Assert.Empty(await world.OutboxIdsAsync(Ct));
    }

    [Fact]
    public async Task Reconcile_MessageYoungerThanAge_IsNotRepublished()
    {
        await using var world = await EmptyWorldAsync();
        await world.EnqueueAsync(Ct, Probe(world));
        await world.PublishAsync(Ct);
        var before = await world.Redis.StreamLengthAsync(world.DomainStream);
        world.Clock.Advance(TimeSpan.FromSeconds(59));

        var round = await world.Reconciler.ReconcileAsync(Ct);

        Assert.Equal(0, round.Republished);
        Assert.Equal(before, await world.Redis.StreamLengthAsync(world.DomainStream));
    }

    [Fact]
    public async Task Reconcile_OnlyMessagesEveryConsumerRecorded_AreDeleted()
    {
        await using var world = await EmptyWorldAsync();
        var consumed = Probe(world);
        var notConsumed = Probe(world);
        var unpublished = Probe(world);
        await world.EnqueueAsync(Ct, consumed, notConsumed);
        await world.PublishAsync(Ct);
        // Only the first reaches the inbox: acknowledge both, record one.
        await world.DrainProjectorAsync(Ct);
        await RemoveFromInboxAsync(world, notConsumed.EventId);
        await world.EnqueueAsync(Ct, unpublished);
        world.Clock.Advance(TimeSpan.FromSeconds(10));

        var round = await world.Reconciler.ReconcileAsync(Ct);

        Assert.Equal(1, round.Deleted);
        Assert.Equivalent(new[] { notConsumed.EventId, unpublished.EventId }, await world.OutboxIdsAsync(Ct));
    }

    [Fact]
    public async Task Reconcile_MoreThanOneBatchWithTheSamePublishedAt_RepublishesAllOfThem()
    {
        await using var world = await EmptyWorldAsync(new() { ["OutboxReconciler:BatchSize"] = "2" });
        var probes = Enumerable.Range(0, 5).Select(_ => Probe(world)).ToArray();
        await world.EnqueueAsync(Ct, probes);
        await world.PublishAsync(Ct);
        await world.Redis.KeyDeleteAsync(world.DomainStream);
        world.Clock.Advance(TimeSpan.FromSeconds(61));

        var round = await world.Reconciler.ReconcileAsync(Ct);

        // The publisher stamped one published_at for the whole pass: paging by it alone would stop at 2.
        Assert.Equal(5, round.Republished);
        Assert.Equal(RepublishStop.Drained, round.Stop);
        var ids = (await world.Redis.StreamRangeAsync(world.DomainStream)).Select(e => Guid.Parse(e["messageId"].ToString()));
        Assert.Equivalent(probes.Select(p => p.EventId), ids);
    }

    [Fact]
    public async Task Reconcile_ConsumerBacklogAboveLimit_SkipsRepublishing()
    {
        await using var world = await EmptyWorldAsync(new() { ["OutboxReconciler:MaxBacklog"] = "1" });
        await world.DrainProjectorAsync(Ct);
        var probes = Enumerable.Range(0, 3).Select(_ => Probe(world)).ToArray();
        await world.EnqueueAsync(Ct, probes);
        await world.PublishAsync(Ct);
        var before = await world.Redis.StreamLengthAsync(world.DomainStream);
        world.Clock.Advance(TimeSpan.FromSeconds(61));

        var round = await world.Reconciler.ReconcileAsync(Ct);

        Assert.Equal(0, round.Republished);
        Assert.Equal(RepublishStop.Backlog, round.Stop);
        Assert.Equal(before, await world.Redis.StreamLengthAsync(world.DomainStream));
    }

    private Task<DomainWorld> EmptyWorldAsync(Dictionary<string, string?>? settings = null) =>
        DomainWorld.CreateAsync(postgres, mongo, redis, database, settings);

    private static async Task RemoveFromInboxAsync(DomainWorld world, Guid messageId)
    {
        var dataSource = world.Workers.GetRequiredService<Npgsql.NpgsqlDataSource>();
        await using var command = dataSource.CreateCommand("DELETE FROM messaging.inbox WHERE message_id = $1");
        command.Parameters.AddWithValue(messageId);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static ProbeChanged Probe(DomainWorld world) =>
        new(Guid.CreateVersion7(), world.Clock.GetUtcNow(), Guid.CreateVersion7());
}
