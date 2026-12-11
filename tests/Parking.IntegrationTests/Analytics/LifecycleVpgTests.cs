using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Parking.Application.Ingestion;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Analytics;

/// <summary><see cref="LifecycleScenarios"/> in variant V-PG, where what was archived is deleted and cannot come back.</summary>
[Trait("Category", "Integration")]
public sealed class LifecycleVpgTests(PostgresFixture postgres, MongoFixture mongo, RedisFixture redis) : LifecycleScenarios
{
    public override async Task<LifecycleWorld> CreateAsync(int slots = 1, bool enabled = true, Action<IServiceCollection>? configure = null) =>
        await PostgresLifecycleWorld.CreateAsync(postgres, mongo, redis, slots, enabled, configure);

    /// <summary>The delete cannot be undone: an event that came in after the aggregation is not in its summaries yet.</summary>
    [Fact]
    public async Task Run_NotYetAggregatedEvents_AreLeftAlone()
    {
        await using var world = await CreateAsync();
        var slot = world.Slots[0];
        var aggregated = await world.EventAsync(slot, "occupied", Old(20));
        await world.EventAsync(slot, "occupied", Old(28));
        await world.AggregateAsync();
        // Received after the aggregation: its hour has not been computed with it.
        var unaggregated = await world.EventAsync(slot, "free", Old(22));

        await world.Lifecycle.RunAsync(Ct);

        Assert.Equal([aggregated], await world.ExpiringAsync());
        Assert.True(await world.IsKeptAsync(unaggregated));
        await world.AssertExpiringOnlyIfArchivedAsync();
    }

    /// <summary>The line is the only copy once the row is deleted: every column, instants to the millisecond.</summary>
    [Fact]
    public async Task Run_Archive_KeepsEveryColumn()
    {
        await using var world = await CreateAsync();
        var slot = world.Slots[0];
        var stored = new OccupancyEvent(
            Guid.CreateVersion7(), Guid.CreateVersion7(), slot, world.ParkId, world.ZoneId, "occupied", Old(20).AddMilliseconds(123),
            world.UtcNow.AddMilliseconds(456), "multi-v2", """{"i":1,"l":5000000000,"d":1.0,"s":"ção","a":[1,{"x":2.5}],"z":"a\u0000b"}""");
        Assert.Equal(AppendOutcome.Accepted, await world.Services.GetRequiredService<IOccupancyEventStore>().AppendAsync(stored, Ct));
        await world.EventAsync(slot, "free", Old(28));
        await world.AggregateAsync();

        Assert.Equal(1, (await world.Lifecycle.RunAsync(Ct)).Archived);

        var batch = Assert.Single(await world.BatchesAsync());
        using var line = JsonDocument.Parse(Assert.Single(world.ReadLines(batch.File, out _)));
        var archived = line.RootElement;
        Guid Id(string name) => archived.GetProperty(name).GetGuid();
        DateTimeOffset Instant(string name) => archived.GetProperty(name).GetDateTimeOffset();
        Assert.Equal(
            (stored.EventId, stored.SensorId, stored.SlotId, stored.ParkId, stored.ZoneId),
            (Id("eventId"), Id("sensorId"), Id("slotId"), Id("parkId"), Id("zoneId")));
        Assert.Equal(stored.Type, archived.GetProperty("type").GetString());
        Assert.Equal((stored.OccurredAt, stored.ReceivedAt), (Instant("occurredAt"), Instant("receivedAt")));
        Assert.Equal(stored.SensorType, archived.GetProperty("sensorType").GetString());
        using var sent = JsonDocument.Parse(stored.MetadataJson!);
        Assert.True(JsonElement.DeepEquals(sent.RootElement, archived.GetProperty("metadata")), archived.GetRawText());
        Assert.Equal(10, archived.EnumerateObject().Count());
    }

    protected override async Task AssertMarkedAsync(LifecycleWorld world, Guid[] expiring, Guid[] kept, DateTime markedAfter)
    {
        foreach (var id in kept)
        {
            Assert.True(await world.IsKeptAsync(id));
        }
    }
}
