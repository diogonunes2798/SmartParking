using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Parking.Application.DomainProjection;
using Parking.Application.Sessions;
using Parking.Domain.Common;
using Parking.IntegrationTests.Fixtures;
using StackExchange.Redis;

namespace Parking.IntegrationTests.DomainProjection;

/// <summary>
/// Inbox retention (F3-DOMAIN item 7; F4-LIFE): a row goes only when its outbox row is gone and no
/// copy of the message can still be in stream:domain, judged by stream positions and never by age. A
/// group recreated from the start replays whatever the stream still holds, and revenue is additive.
/// </summary>
[Collection(DomainProjectionDefinition.Name)]
[Trait("Category", "Integration")]
public sealed class InboxRetentionTests(PostgresFixture postgres, MongoFixture mongo, RedisFixture redis, DomainDatabase database)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Run_EntriesStillInTheStream_KeepsTheRowsSoAReplayAddsNothing()
    {
        await using var world = await WorldAsync();
        var slot = await DeliverPaymentAsync(world, 5.00m);

        var deleted = await Retention(world).RunAsync(Ct);
        await world.Redis.StreamDeleteConsumerGroupAsync(world.DomainStream, RevenueProjector.ConsumerName);
        await world.DrainProjectorAsync(Ct);

        Assert.Equal(0, deleted);
        Assert.Equal(5.00m, await RevenueAsync(world, slot));
    }

    [Fact]
    public async Task Run_EntriesTrimmedFromTheStream_DeletesTheRowsOfEveryConsumer()
    {
        await using var world = await WorldAsync();
        await DeliverPaymentAsync(world, 5.00m);
        await TrimToALaterEntryAsync(world);

        var deleted = await Retention(world).RunAsync(Ct);

        Assert.Equal(2, deleted);                                   // configuration and revenue
        Assert.Empty(await world.InboxAsync(RevenueProjector.ConsumerName, Ct));
        Assert.Empty(await world.InboxAsync("configuration", Ct));
    }

    [Fact]
    public async Task Run_OutboxRowStillThere_KeepsTheRows()
    {
        await using var world = await WorldAsync();
        await DeliverPaymentAsync(world, 5.00m, reconcile: false);
        await TrimToALaterEntryAsync(world);

        Assert.Equal(0, await Retention(world).RunAsync(Ct));
    }

    [Fact]
    public async Task Run_LaterCopyOfTheSameMessage_CountsFromThatCopy()
    {
        await using var world = await WorldAsync();
        var slot = await DeliverPaymentAsync(world, 5.00m, reconcile: false);
        var original = (await world.Redis.StreamRangeAsync(world.DomainStream)).Single();
        await Task.Delay(5, Ct);                                    // a later stream id, in a later millisecond
        var copy = (string)(await world.Redis.StreamAddAsync(world.DomainStream, original.Values))!;
        await world.DrainProjectorAsync(Ct);
        await world.Reconciler.ReconcileAsync(Ct);
        // Only the first copy leaves the stream.
        await world.Redis.ExecuteAsync("XTRIM", world.DomainStream, "MINID", copy);

        var deleted = await Retention(world).RunAsync(Ct);

        Assert.Equal(0, deleted);
        Assert.Equal(5.00m, await RevenueAsync(world, slot));
    }

    [Fact]
    public async Task Run_WithinTheMargin_KeepsTheRows()
    {
        await using var world = await WorldAsync(margin: "1.00:00:00");
        await DeliverPaymentAsync(world, 5.00m);
        await TrimToALaterEntryAsync(world);

        Assert.Equal(0, await Retention(world).RunAsync(Ct));
    }

    [Fact]
    public async Task Run_RowWithoutAStreamPosition_IsNeverDeleted()
    {
        await using var world = await WorldAsync();
        await DeliverPaymentAsync(world, 5.00m);
        // As a row written before the position was recorded, next to one that has it.
        await using (var command = world.Workers.GetRequiredService<NpgsqlDataSource>().CreateCommand("UPDATE messaging.inbox SET stream_ms = NULL WHERE consumer = 'configuration'"))
        {
            await command.ExecuteNonQueryAsync(Ct);
        }

        await TrimToALaterEntryAsync(world);

        Assert.Equal(0, await Retention(world).RunAsync(Ct));
    }

    [Fact]
    public async Task Run_EmptyStream_KeepsTheRows()
    {
        await using var world = await WorldAsync();
        await DeliverPaymentAsync(world, 5.00m);
        await world.Redis.ExecuteAsync("XTRIM", world.DomainStream, "MAXLEN", "0");

        Assert.Equal(0, await Retention(world).RunAsync(Ct));
    }

    [Fact]
    public async Task Run_LifecycleDisabled_KeepsTheRows()
    {
        await using var world = await WorldAsync(enabled: false);
        await DeliverPaymentAsync(world, 5.00m);
        await TrimToALaterEntryAsync(world);

        Assert.Equal(0, await Retention(world).RunAsync(Ct));
    }

    private Task<DomainWorld> WorldAsync(bool enabled = true, string margin = "00:00:00") =>
        DomainWorld.CreateAsync(postgres, mongo, redis, database, new()
        {
            ["Lifecycle:Enabled"] = enabled ? "true" : "false",
            ["Lifecycle:ArchiveDirectory"] = Path.GetTempPath(),
            ["Lifecycle:InboxMargin"] = margin,
        });

    private static InboxRetention Retention(DomainWorld world) => world.Workers.GetRequiredService<InboxRetention>();

    /// <summary>One payment published, consumed by both consumers and, unless told otherwise, cleaned from the outbox.</summary>
    private static async Task<Guid> DeliverPaymentAsync(DomainWorld world, decimal amount, bool reconcile = true)
    {
        var slot = Guid.CreateVersion7();
        var at = new DateTimeOffset(2027, 7, 5, 9, 0, 0, TimeSpan.Zero);
        await world.EnqueueAsync(Ct, new SessionPaid(
            Guid.CreateVersion7(), world.Clock.GetUtcNow(), Guid.CreateVersion7(), Guid.CreateVersion7(), slot,
            amount, at, Guid.CreateVersion7(), Guid.CreateVersion7(), VehicleType.Car));
        await world.PublishAsync(Ct);
        await world.DrainProjectorAsync(Ct);
        if (reconcile)
        {
            Assert.Equal(1, (await world.Reconciler.ReconcileAsync(Ct)).Deleted);
        }

        return slot;
    }

    /// <summary>Adds a later entry (not an event of ours) and drops everything before it.</summary>
    private static async Task TrimToALaterEntryAsync(DomainWorld world)
    {
        await Task.Delay(5, Ct);
        var later = (string)(await world.Redis.StreamAddAsync(world.DomainStream, "note", "later"))!;
        await world.Redis.ExecuteAsync("XTRIM", world.DomainStream, "MINID", later);
    }

    private static async Task<decimal> RevenueAsync(DomainWorld world, Guid slotId)
    {
        await using var command = world.Workers.GetRequiredService<NpgsqlDataSource>()
            .CreateCommand("SELECT sum(amount) FROM analytics.revenue_month WHERE slot_id = $1");
        command.Parameters.AddWithValue(slotId);
        return (decimal)(await command.ExecuteScalarAsync(Ct))!;
    }
}
