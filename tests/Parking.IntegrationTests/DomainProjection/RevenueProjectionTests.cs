using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Parking.Application.Analytics;
using Parking.Application.Sessions;
using Parking.Domain.Common;
using Parking.IntegrationTests.Fixtures;
using StackExchange.Redis;

namespace Parking.IntegrationTests.DomainProjection;

/// <summary>
/// Scenario D1 for revenue (spec sections 6.1, 7.2 and 12; decisions F4-D3, F4-D4, F4-AGG): the
/// revenue projector adds each <c>sessions.paid</c> once to the hour, day, ISO week and month of its
/// <c>paidAt</c> in UTC (Q13). The expected values are worked out by hand here.
/// </summary>
[Collection(DomainProjectionDefinition.Name)]
[Trait("Category", "Integration")]
public sealed class RevenueProjectionTests(PostgresFixture postgres, MongoFixture mongo, RedisFixture redis, DomainDatabase database)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("Scenario", "D1")]
    public async Task Project_KnownPayments_AggregatesExactlyByUtcPeriodAndOnlyOnce()
    {
        // A session in another time zone must not move any bucket.
        await using var world = await DomainWorld.CreateAsync(postgres, mongo, redis, database, new()
        {
            ["ConnectionStrings:Postgres"] = database.AppConnectionString + ";Timezone=Europe/Lisbon",
        });
        var a = new Place(Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), VehicleType.Car);
        var b = new Place(Guid.CreateVersion7(), Guid.CreateVersion7(), a.ZoneId, VehicleType.Van);
        // 2027-03-31 is a Wednesday: its ISO week starts on Monday 03-29 and ends on Sunday 04-04.
        await world.EnqueueAsync(
            Ct,
            Paid(world, a, At(3, 31, 22, 59, 59), 1.50m),
            Paid(world, a, At(3, 31, 23, 0, 0), 2.25m),
            Paid(world, a, At(3, 31, 23, 30, 0), 0.10m),
            Paid(world, a, At(4, 1, 0, 0, 0), 4.00m),
            Paid(world, b, At(4, 4, 23, 59, 59).AddMilliseconds(999), 10.00m),
            Paid(world, b, At(4, 5, 0, 0, 0), 7.00m));
        await world.PublishAsync(Ct);

        await world.DrainProjectorAsync(Ct);
        // Every message delivered a second time: the inbox keeps the sums unchanged.
        foreach (var entry in await world.Redis.StreamRangeAsync(world.DomainStream))
        {
            await world.Redis.StreamAddAsync(world.DomainStream, entry.Values);
        }

        await world.DrainProjectorAsync(Ct);

        await AssertRowsAsync(world, "hour", a, (At(3, 31, 22, 0, 0), 1.50m, 1), (At(3, 31, 23, 0, 0), 2.35m, 2), (At(4, 1, 0, 0, 0), 4.00m, 1));
        await AssertRowsAsync(world, "hour", b, (At(4, 4, 23, 0, 0), 10.00m, 1), (At(4, 5, 0, 0, 0), 7.00m, 1));
        await AssertRowsAsync(world, "day", a, (At(3, 31, 0, 0, 0), 3.85m, 3), (At(4, 1, 0, 0, 0), 4.00m, 1));
        await AssertRowsAsync(world, "day", b, (At(4, 4, 0, 0, 0), 10.00m, 1), (At(4, 5, 0, 0, 0), 7.00m, 1));
        await AssertRowsAsync(world, "week", a, (At(3, 29, 0, 0, 0), 7.85m, 4));
        await AssertRowsAsync(world, "week", b, (At(3, 29, 0, 0, 0), 10.00m, 1), (At(4, 5, 0, 0, 0), 7.00m, 1));
        await AssertRowsAsync(world, "month", a, (At(3, 1, 0, 0, 0), 3.85m, 3), (At(4, 1, 0, 0, 0), 4.00m, 1));
        await AssertRowsAsync(world, "month", b, (At(4, 1, 0, 0, 0), 17.00m, 2));
        Assert.Equal(0, await world.StreamPendingAsync(RevenueConsumer));
    }

    [Fact]
    public async Task Reconcile_MessageRecordedOnlyByConfiguration_IsKeptInTheOutbox()
    {
        await using var world = await DomainWorld.CreateAsync(postgres, mongo, redis, database);
        var paid = Paid(world, new Place(Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), VehicleType.Car), At(5, 3, 8, 0, 0), 3.00m);
        await world.EnqueueAsync(Ct, paid);
        await world.PublishAsync(Ct);
        await world.DrainConfigurationAsync(Ct);

        var round = await world.Reconciler.ReconcileAsync(Ct);

        Assert.Equal(0, round.Deleted);
        Assert.Equal([paid.EventId], await world.OutboxIdsAsync(Ct));
    }

    [Fact]
    public async Task Project_UnreadablePayment_IsNotRecordedSoTheOutboxKeepsIt()
    {
        await using var world = await DomainWorld.CreateAsync(postgres, mongo, redis, database);
        var unreadable = new UnreadablePayment(Guid.CreateVersion7(), world.Clock.GetUtcNow());
        var place = new Place(Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), VehicleType.Car);
        var readable = Paid(world, place, At(5, 4, 8, 0, 0), 5.00m);
        await world.EnqueueAsync(Ct, unreadable, readable);
        await world.PublishAsync(Ct);

        await world.DrainProjectorAsync(Ct);
        await world.Reconciler.ReconcileAsync(Ct);

        Assert.Equal([readable.EventId], await world.InboxAsync(RevenueConsumer, Ct));
        Assert.Equal([unreadable.EventId], await world.OutboxIdsAsync(Ct));
        await AssertRowsAsync(world, "hour", place, (At(5, 4, 8, 0, 0), 5.00m, 1));
        Assert.Equal(0, await world.StreamPendingAsync(RevenueConsumer));
    }

    /// <summary>
    /// The revenue projector runs on every Workers instance and a claimed message can reach two of
    /// them at once: concurrent applications of overlapping batches must count each payment once.
    /// </summary>
    [Fact]
    public async Task Apply_OverlappingBatchesInParallel_CountsEachPaymentOnceWithoutDeadlock()
    {
        await using var world = await DomainWorld.CreateAsync(postgres, mongo, redis, database);
        var ledger = world.Workers.GetRequiredService<IRevenueLedger>();
        var places = Enumerable.Range(0, 3)
            .Select(_ => new Place(Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), VehicleType.Car))
            .ToArray();
        for (var round = 0; round < 20; round++)
        {
            var messages = Enumerable.Range(0, 12)
                .Select(i => new RevenueMessage(
                    Guid.CreateVersion7(),
                    RevenueEntry.From(Paid(world, places[i % 3], At(6, 1 + round % 3, 10, i % 3, 0), 1.00m)),
                    round))
                .ToArray();

            // Four instances at once, each with the whole set or a part of it, in different orders.
            await Task.WhenAll(
                ledger.ApplyAsync(RevenueConsumer, messages, Ct),
                ledger.ApplyAsync(RevenueConsumer, messages.Reverse().ToArray(), Ct),
                ledger.ApplyAsync(RevenueConsumer, messages[3..9], Ct),
                ledger.ApplyAsync(RevenueConsumer, [.. messages[6..], .. messages[..6]], Ct));
        }

        foreach (var place in places)
        {
            await using var command = world.Workers.GetRequiredService<NpgsqlDataSource>().CreateCommand(
                "SELECT sum(amount), sum(payments)::bigint FROM analytics.revenue_month WHERE slot_id = $1");
            command.Parameters.AddWithValue(place.SlotId);
            await using var reader = await command.ExecuteReaderAsync(Ct);
            Assert.True(await reader.ReadAsync(Ct));
            Assert.Equal((80.00m, 80L), (reader.GetDecimal(0), reader.GetInt64(1)));
        }
    }

    private const string RevenueConsumer = "revenue";

    private static DateTimeOffset At(int month, int day, int hour, int minute, int second) =>
        new(2027, month, day, hour, minute, second, TimeSpan.Zero);

    private static SessionPaid Paid(DomainWorld world, Place place, DateTimeOffset paidAt, decimal amount) => new(
        Guid.CreateVersion7(), world.Clock.GetUtcNow(), Guid.CreateVersion7(), Guid.CreateVersion7(), place.SlotId,
        amount, paidAt, place.ParkId, place.ZoneId, place.VehicleType);

    private static async Task AssertRowsAsync(
        DomainWorld world, string level, Place place, params (DateTimeOffset Period, decimal Amount, long Payments)[] expected)
    {
        await using var command = world.Workers.GetRequiredService<NpgsqlDataSource>().CreateCommand(
            $"SELECT period_start, park_id, zone_id, vehicle_type, amount, payments FROM analytics.revenue_{level} WHERE slot_id = $1 ORDER BY period_start");
        command.Parameters.AddWithValue(place.SlotId);
        var rows = new List<(DateTimeOffset Period, decimal Amount, long Payments)>();
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            Assert.Equal(place.ParkId, reader.GetGuid(1));
            Assert.Equal(place.ZoneId, reader.GetGuid(2));
            Assert.Equal(place.VehicleType.ToString(), reader.GetString(3));
            rows.Add((reader.GetFieldValue<DateTimeOffset>(0).ToUniversalTime(), reader.GetDecimal(4), reader.GetInt64(5)));
        }

        Assert.Equal(expected, rows);
    }

    private sealed record Place(Guid SlotId, Guid ParkId, Guid ZoneId, VehicleType VehicleType);

    /// <summary>A message with the payment's type name but none of its fields.</summary>
    private sealed record UnreadablePayment(Guid EventId, DateTimeOffset OccurredAt)
        : Parking.Application.Messaging.OutboxEvent(EventId, OccurredAt)
    {
        public override string Type => "sessions.paid";
    }
}
