using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.IO.Compression;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using Parking.Application.Diagnostics;
using Parking.Application.Ingestion;
using Parking.Application.Lifecycle;
using Parking.Infrastructure.Mongo.Archive;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Analytics;

/// <summary>
/// The lifecycle (spec section 7.4; mongodb.md; F4-D1, F4-D2, F4-LIFE): old events are exported,
/// verified and only then given <c>expireAt</c>. Every failure test ends with the invariant that
/// nothing expires without a verified copy; <see cref="Run_EligibleEvents_ArchivesThenExpiresThem"/>
/// is the positive control, without which a lifecycle that does nothing would pass them all.
/// </summary>
[Trait("Category", "Integration")]
public sealed class LifecycleTests(PostgresFixture postgres, MongoFixture mongo, RedisFixture redis)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static DateTimeOffset Old(int day, int hour = 12) => new(2026, 12, day, hour, 0, 0, TimeSpan.Zero);

    private static DateTimeOffset Recent => new(2027, 3, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Run_EligibleEvents_ArchivesThenExpiresThem()
    {
        await using var world = await LifecycleWorld.CreateAsync(postgres, mongo, redis, slots: 2);
        var (a, b) = (world.Slots[0], world.Slots[1]);
        Guid[] eligible =
        [
            await world.EventAsync(a, "occupied", Old(25)),
            await world.EventAsync(a, "free", Old(26)),
            await world.EventAsync(b, "occupied", Old(20)),
            await world.EventAsync(b, "free", Old(21)),
        ];
        var anchorA = await world.EventAsync(a, "occupied", Old(28));
        var anchorB = await world.EventAsync(b, "occupied", Old(22));
        var recent = await world.EventAsync(a, "free", Recent);
        await world.AggregateAsync();
        await ClearPendingAsync(world);
        var before = DateTime.UtcNow;

        var result = await world.Lifecycle.RunAsync(Ct);

        Assert.Equal(4, result.Archived);
        Assert.Equivalent(eligible, await world.ExpiringAsync(), strict: true);
        Assert.Equal(LifecycleWorld.Boundary, await world.ArchivedBeforeAsync());
        var batches = await world.BatchesAsync();
        Assert.Equal(2, batches.Count);                       // four events in batches of three
        Assert.All(batches, batch => Assert.Equal("Marked", batch.State));
        Assert.Equal(batches.Count, Directory.GetFiles(world.Directory, "*.ndjson.gz").Length);
        // expireAt follows the real clock, which the TTL monitor uses, not the simulated one (2027).
        var expireAt = (await world.DocumentAsync(eligible[0]))["expireAt"].ToUniversalTime();
        Assert.InRange(expireAt, before.AddMinutes(-1), DateTime.UtcNow.AddMinutes(1));
        foreach (var kept in new[] { anchorA, anchorB, recent })
        {
            Assert.False((await world.DocumentAsync(kept)).Contains("expireAt"));
        }

        await world.AssertExpiringOnlyIfArchivedAsync();
        Assert.Equal(0, (await world.Lifecycle.RunAsync(Ct)).Archived);
    }

    [Fact]
    public async Task Metrics_ArchivedAndLateEvents_AreCounted()
    {
        await using var world = await LifecycleWorld.CreateAsync(postgres, mongo, redis);
        var counted = new ConcurrentDictionary<string, long>();
        var factory = world.Aggregation.Services.GetRequiredService<IMeterFactory>();
        using var listener = new MeterListener
        {
            InstrumentPublished = (instrument, current) =>
            {
                // Only this host's meter: other tests run their own in parallel.
                if (ReferenceEquals(instrument.Meter.Scope, factory))
                {
                    current.EnableMeasurementEvents(instrument);
                }
            },
        };
        listener.SetMeasurementEventCallback<long>((instrument, value, _, _) => counted.AddOrUpdate(instrument.Name, value, (_, sum) => sum + value));
        listener.Start();
        await ThreeOldEventsAsync(world);

        await world.Lifecycle.RunAsync(Ct);
        world.Aggregation.Clock.Advance(TimeSpan.FromMinutes(1));
        await world.EventAsync(world.Slots[0], "free", Old(24));   // before the boundary, received after the last run
        await world.AggregateAsync();

        Assert.Equal(2, counted[AnalyticsMetrics.ArchivedName]);
        Assert.Equal(1, counted[AnalyticsMetrics.LateBeforeArchiveName]);
    }

    [Fact]
    public async Task Run_PendingOrNotYetAggregatedEvents_AreLeftAlone()
    {
        await using var world = await LifecycleWorld.CreateAsync(postgres, mongo, redis);
        var slot = world.Slots[0];
        var applied = await world.EventAsync(slot, "occupied", Old(20));
        var pending = await world.EventAsync(slot, "free", Old(21));
        await world.EventAsync(slot, "occupied", Old(28));
        await world.AggregateAsync();
        // The projector cleared the first two; the second is still pending.
        await world.Events.UpdateOneAsync(Id(applied), new BsonDocument("$unset", new BsonDocument("pending", "")), cancellationToken: Ct);
        // Received after the aggregation: its hour has not been computed with it.
        var unaggregated = await world.EventAsync(slot, "free", Old(22));
        await world.Events.UpdateOneAsync(Id(unaggregated), new BsonDocument("$unset", new BsonDocument("pending", "")), cancellationToken: Ct);

        await world.Lifecycle.RunAsync(Ct);

        Assert.Equal([applied], await world.ExpiringAsync());
        Assert.True((await world.DocumentAsync(pending))["pending"].AsBoolean);
        await world.AssertExpiringOnlyIfArchivedAsync();
    }

    [Fact]
    public async Task Run_EventArrivingBetweenExportAndMark_IsNotExpired()
    {
        LifecycleWorld? current = null;
        Guid late = default;
        await using var world = await LifecycleWorld.CreateAsync(postgres, mongo, redis, configure: services =>
            DecorateArchive(services, afterWrite: async _ =>
            {
                if (late == default)
                {
                    // Eligible by date and not pending, but not in the file just written.
                    late = await current!.EventAsync(current.Slots[0], "free", Old(23));
                    await ClearPendingAsync(current);
                    // Received before the watermark too: eligible by every condition of the selection.
                    await current.Events.UpdateOneAsync(
                        Id(late), new BsonDocument("$set", new BsonDocument("receivedAt", LifecycleWorld.Now.UtcDateTime)), cancellationToken: Ct);
                }
            }));
        current = world;
        await ThreeOldEventsAsync(world);

        await world.Lifecycle.RunAsync(Ct);

        Assert.NotEqual(Guid.Empty, late);
        Assert.DoesNotContain(late, await world.ExpiringAsync());
        Assert.Equal(2, (await world.ExpiringAsync()).Count);
        await world.AssertExpiringOnlyIfArchivedAsync();
    }

    [Fact]
    public async Task Run_ExportFails_ExpiresNothing()
    {
        await using var world = await LifecycleWorld.CreateAsync(postgres, mongo, redis, configure: services =>
            DecorateArchive(services, beforeWrite: () => throw new IOException("disk full")));
        await ThreeOldEventsAsync(world);

        await Assert.ThrowsAsync<IOException>(() => world.Lifecycle.RunAsync(Ct));

        Assert.Empty(await world.ExpiringAsync());
        Assert.Empty(await world.BatchesAsync());
    }

    [Theory]
    [InlineData("truncate")]
    [InlineData("flip")]
    [InlineData("delete")]
    [InlineData("altered")]    // a readable file with one value changed: only the hash can tell
    [InlineData("shorter")]    // a readable file with one line missing
    public async Task Run_FileDamagedBeforeVerification_ExpiresNothingThenArchivesAgain(string damage)
    {
        var damaged = false;
        LifecycleWorld? current = null;
        await using var world = await LifecycleWorld.CreateAsync(postgres, mongo, redis, configure: services =>
            DecorateArchive(services, afterWrite: file =>
            {
                if (!damaged)
                {
                    damaged = true;
                    Damage(Path.Combine(current!.Directory, file.FileName), damage);
                }

                return Task.CompletedTask;
            }));
        current = world;
        await ThreeOldEventsAsync(world);

        var first = await world.Lifecycle.RunAsync(Ct);

        Assert.True(first.VerificationFailed);
        Assert.Empty(await world.ExpiringAsync());
        Assert.Equal("Failed", Assert.Single(await world.BatchesAsync()).State);

        var second = await world.Lifecycle.RunAsync(Ct);

        Assert.Equal(2, second.Archived);
        await world.AssertExpiringOnlyIfArchivedAsync();
    }

    [Fact]
    public async Task Run_MarkingFailsHalfway_ResumesFromTheSameFile()
    {
        var failures = 1;
        await using var world = await LifecycleWorld.CreateAsync(postgres, mongo, redis, configure: services =>
        {
            services.AddSingleton<IArchivableEvents>(provider => new HalfMarkingEvents(
                ActivatorUtilities.CreateInstance<MongoArchivableEvents>(provider), () => failures-- > 0));
        });
        await ThreeOldEventsAsync(world);

        await Assert.ThrowsAsync<TimeoutException>(() => world.Lifecycle.RunAsync(Ct));
        Assert.Single(await world.ExpiringAsync());
        // Written before anything can expire: a crash here must not let those hours be computed again.
        Assert.Equal(LifecycleWorld.Boundary, await world.ArchivedBeforeAsync());
        await world.AssertExpiringOnlyIfArchivedAsync();
        // The marked half is gone before the retry, as the TTL monitor would have it.
        await world.ExpireNowAsync();

        await world.Lifecycle.RunAsync(Ct);

        var batch = Assert.Single(await world.BatchesAsync());
        Assert.Equal("Marked", batch.State);
        Assert.Equal(2, world.ReadFile(batch.File, out _).Count);   // the file still holds the deleted one
        Assert.Single(await world.ExpiringAsync());
        await world.AssertExpiringOnlyIfArchivedAsync();
    }

    [Fact]
    public async Task Run_IdleSlot_KeepsEveryEventOfItsLatestInstant()
    {
        await using var world = await LifecycleWorld.CreateAsync(postgres, mongo, redis);
        var slot = world.Slots[0];
        var older = await world.EventAsync(slot, "occupied", Old(20));
        var tiedLow = await world.EventAsync(slot, "occupied", Old(22), Guid.Parse("11111111-1111-7111-8111-111111111111"));
        var tiedHigh = await world.EventAsync(slot, "free", Old(22), Guid.Parse("eeeeeeee-eeee-7eee-8eee-eeeeeeeeeeee"));
        await world.AggregateAsync();
        await ClearPendingAsync(world);

        await world.Lifecycle.RunAsync(Ct);

        Assert.Equal([older], await world.ExpiringAsync());
        Assert.False((await world.DocumentAsync(tiedLow)).Contains("expireAt"));
        Assert.False((await world.DocumentAsync(tiedHigh)).Contains("expireAt"));
    }

    [Fact]
    public async Task Run_Disabled_ChangesNothing()
    {
        await using var world = await LifecycleWorld.CreateAsync(postgres, mongo, redis, enabled: false);
        await ThreeOldEventsAsync(world);

        var result = await world.Lifecycle.RunAsync(Ct);

        Assert.Equal(0, result.Archived);
        Assert.Empty(await world.ExpiringAsync());
        Assert.Null(await world.ArchivedBeforeAsync());
        Assert.Empty(Directory.GetFiles(world.Directory));
    }

    [Fact]
    public async Task Run_WithoutOrAheadOfTheAggregation_NeverPassesWhatWasComputed()
    {
        await using var world = await LifecycleWorld.CreateAsync(postgres, mongo, redis);
        var slot = world.Slots[0];
        await world.EventAsync(slot, "occupied", Old(20));
        await world.EventAsync(slot, "free", Old(21));
        await ClearPendingAsync(world);

        Assert.Equal(0, (await world.Lifecycle.RunAsync(Ct)).Archived);
        Assert.Empty(await world.ExpiringAsync());

        // The aggregation is behind: it has only computed up to 2026-12-20 18:00.
        await world.AggregateAsync();
        var computed = new DateTimeOffset(2026, 12, 20, 18, 0, 0, TimeSpan.Zero);
        await world.Aggregation.ExecuteAsync("UPDATE analytics.aggregation_state SET aggregated_until = $1", computed);

        await world.Lifecycle.RunAsync(Ct);

        Assert.Equal(computed, await world.ArchivedBeforeAsync());
        Assert.Empty(await world.ExpiringAsync());   // the only event before it is that slot's anchor
    }

    [Fact]
    public async Task Run_AfterExpiry_FrozenHoursStayAndLaterOnesStartFromTheAnchor()
    {
        await using var world = await LifecycleWorld.CreateAsync(postgres, mongo, redis);
        var slot = world.Slots[0];
        await world.EventAsync(slot, "free", Old(30, 10));
        await world.EventAsync(slot, "occupied", Old(30, 11));
        await world.AggregateAsync();
        await ClearPendingAsync(world);
        var frozen = (await world.Aggregation.RowsAsync("day", slot)).Where(row => row.Period < LifecycleWorld.Boundary.AddHours(-2)).ToList();
        Assert.Equal(1, (await world.Lifecycle.RunAsync(Ct)).Archived);
        await world.ExpireNowAsync();

        // A late event after the boundary makes the aggregation compute from there again.
        await world.EventAsync(slot, "occupied", LifecycleWorld.Boundary.AddHours(1));
        await world.AggregateAsync();

        Assert.Equal(frozen, (await world.Aggregation.RowsAsync("day", slot)).Where(row => row.Period < LifecycleWorld.Boundary.AddHours(-2)).ToList());
        var hour = (await world.Aggregation.RowsAsync("hour", slot)).Single(row => row.Period == LifecycleWorld.Boundary.AddHours(1));
        Assert.Equal((3600m, 0), (hour.Occupied, hour.Transitions));   // occupied since the anchor
    }

    [Fact]
    public async Task Run_Archive_KeepsEveryFieldAndType()
    {
        await using var world = await LifecycleWorld.CreateAsync(postgres, mongo, redis);
        var slot = world.Slots[0];
        var id = Guid.CreateVersion7();
        var store = world.Aggregation.Services.GetRequiredService<IOccupancyEventStore>();
        await store.AppendAsync(
            new OccupancyEvent(
                id, Guid.CreateVersion7(), slot, world.ParkId, world.ZoneId, "occupied", Old(20).AddMilliseconds(123),
                world.Aggregation.Clock.GetUtcNow(), "multi-v2",
                """{"i":1,"l":5000000000,"d":1.0,"s":"ção","b":true,"n":null,"a":[1,{"x":2.5}]}"""),
            Ct);
        await world.EventAsync(slot, "free", Old(28));
        await world.AggregateAsync();
        await ClearPendingAsync(world);
        var stored = await world.DocumentAsync(id);

        await world.Lifecycle.RunAsync(Ct);

        var batch = Assert.Single(await world.BatchesAsync());
        Assert.Equal(stored, Assert.Single(world.ReadFile(batch.File, out _)));
    }

    /// <summary>Two eligible events and the slot's anchor, aggregated and applied.</summary>
    private static async Task ThreeOldEventsAsync(LifecycleWorld world)
    {
        var slot = world.Slots[0];
        await world.EventAsync(slot, "occupied", Old(20));
        await world.EventAsync(slot, "free", Old(21));
        await world.EventAsync(slot, "occupied", Old(28));
        await world.AggregateAsync();
        await ClearPendingAsync(world);
    }

    private static Task<MongoDB.Driver.UpdateResult> ClearPendingAsync(LifecycleWorld world) =>
        world.Events.UpdateManyAsync(new BsonDocument(), new BsonDocument("$unset", new BsonDocument("pending", "")), cancellationToken: Ct);

    private static BsonDocument Id(Guid id) => new("_id", new BsonBinaryData(id, GuidRepresentation.Standard));

    private static void Damage(string path, string damage)
    {
        if (damage == "delete")
        {
            File.Delete(path);
            return;
        }

        if (damage is "altered" or "shorter")
        {
            var lines = Decompress(path).Split('\n', StringSplitOptions.RemoveEmptyEntries);
            Compress(path, damage == "shorter"
                ? lines[0] + "\n"
                : string.Join('\n', lines).Replace("occupied", "occupiex", StringComparison.Ordinal) + "\n");
            return;
        }

        var bytes = File.ReadAllBytes(path);
        if (damage == "truncate")
        {
            File.WriteAllBytes(path, bytes[..(bytes.Length / 2)]);
            return;
        }

        bytes[bytes.Length / 2] ^= 0xFF;
        File.WriteAllBytes(path, bytes);
    }

    private static string Decompress(string path)
    {
        using var gzip = new GZipStream(File.OpenRead(path), CompressionMode.Decompress);
        using var reader = new StreamReader(gzip);
        return reader.ReadToEnd();
    }

    private static void Compress(string path, string text)
    {
        using var gzip = new GZipStream(File.Create(path), CompressionLevel.Optimal);
        gzip.Write(Encoding.UTF8.GetBytes(text));
    }

    private static void DecorateArchive(
        IServiceCollection services, Func<Task>? beforeWrite = null, Func<ArchiveFile, Task>? afterWrite = null) =>
        services.AddSingleton<IEventArchive>(provider => new HookedArchive(
            ActivatorUtilities.CreateInstance<GzipEventArchive>(provider), beforeWrite, afterWrite));

    private sealed class HookedArchive(IEventArchive inner, Func<Task>? beforeWrite, Func<ArchiveFile, Task>? afterWrite) : IEventArchive
    {
        public async Task<ArchiveFile> WriteAsync(IReadOnlyList<ArchivableEvent> events, CancellationToken cancellationToken)
        {
            if (beforeWrite is not null)
            {
                await beforeWrite();
            }

            var file = await inner.WriteAsync(events, cancellationToken);
            if (afterWrite is not null)
            {
                await afterWrite(file);
            }

            return file;
        }

        public Task<ArchiveContent?> ReadAsync(string fileName, CancellationToken cancellationToken) =>
            inner.ReadAsync(fileName, cancellationToken);
    }

    /// <summary>Marks half of the ids and fails, once.</summary>
    private sealed class HalfMarkingEvents(IArchivableEvents inner, Func<bool> fail) : IArchivableEvents
    {
        public IAsyncEnumerable<IReadOnlyList<ArchivableEvent>> SelectAsync(
            IReadOnlyCollection<Guid> slotIds, DateTimeOffset occurredBefore, DateTimeOffset receivedBefore, int batchSize,
            CancellationToken cancellationToken) =>
            inner.SelectAsync(slotIds, occurredBefore, receivedBefore, batchSize, cancellationToken);

        public async Task<long> MarkExpiredAsync(IReadOnlyCollection<Guid> eventIds, CancellationToken cancellationToken)
        {
            if (!fail())
            {
                return await inner.MarkExpiredAsync(eventIds, cancellationToken);
            }

            await inner.MarkExpiredAsync([.. eventIds.Take(eventIds.Count / 2)], cancellationToken);
            throw new TimeoutException("MongoDB stopped answering halfway.");
        }
    }
}
