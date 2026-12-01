using Parking.Infrastructure.Redis.Occupancy;
using Parking.IntegrationTests.Fixtures;
using StackExchange.Redis;

namespace Parking.IntegrationTests.Redis;

/// <summary>
/// The Lua script of spec section 7.1 step 5 and Q14 (F3 step 7, F3-LUA): order by occurredAt then
/// eventId, duplicates, repeated states, slot and park configuration, and the counters it keeps.
/// Every test uses fresh ids, so tests share the assembly's Redis.
/// </summary>
[Trait("Category", "Integration")]
public sealed class OccupancyScriptTests(RedisFixture redis)
{
    private const long T0 = 1_798_000_000_000;

    private IDatabase Db => redis.Connection.GetDatabase();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Event_NewerThenOlder_NewerWinsAndOlderIsStale()
    {
        var world = await ConfiguredSlotAsync();
        var newer = Change(world.SlotId, "occupied", T0 + 1000);
        var older = Change(world.SlotId, "free", T0 + 999);

        var first = await OccupancyScript.ApplyEventAsync(Db, newer, Ct);
        var second = await OccupancyScript.ApplyEventAsync(Db, older, Ct);

        Assert.Equal(OccupancyScriptResult.Changed, first);
        Assert.Equal(OccupancyScriptResult.Stale, second);
        await AssertSlotAsync(world.SlotId, "occupied", newer);
        Assert.Equal(0, await RedisState.FreeAsync(Db, "park", world.ParkId, "Car"));
    }

    [Fact]
    public async Task Event_TimestampsComparedAsNumbers_999IsOlderThan1000()
    {
        var world = await ConfiguredSlotAsync();

        await OccupancyScript.ApplyEventAsync(Db, Change(world.SlotId, "occupied", 1000), Ct);
        var result = await OccupancyScript.ApplyEventAsync(Db, Change(world.SlotId, "free", 999), Ct);

        Assert.Equal(OccupancyScriptResult.Stale, result);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Event_SameInstant_LargerEventIdWinsInEitherOrder(bool smallerFirst)
    {
        var world = await ConfiguredSlotAsync();
        var smaller = new OccupancyChange(world.SlotId, Guid.Parse("10000000-0000-8000-8000-000000000000"), "occupied", T0);
        var larger = new OccupancyChange(world.SlotId, Guid.Parse("f0000000-0000-8000-8000-000000000000"), "free", T0);

        foreach (var change in smallerFirst ? new[] { smaller, larger } : [larger, smaller])
        {
            await OccupancyScript.ApplyEventAsync(Db, change, Ct);
        }

        await AssertSlotAsync(world.SlotId, "free", larger);
        Assert.Equal(1, await RedisState.FreeAsync(Db, "park", world.ParkId, "Car"));
    }

    [Fact]
    public async Task Event_DeliveredTwice_SecondIsDuplicateAndCountersUnchanged()
    {
        var world = await ConfiguredSlotAsync();
        var change = Change(world.SlotId, "occupied", T0);

        await OccupancyScript.ApplyEventAsync(Db, change, Ct);
        var again = await OccupancyScript.ApplyEventAsync(Db, change, Ct);

        Assert.Equal(OccupancyScriptResult.Duplicate, again);
        Assert.Equal(0, await RedisState.FreeAsync(Db, "park", world.ParkId, "Car"));
        Assert.Equal(0, await RedisState.FreeAsync(Db, "zone", world.ZoneId, "Car"));
    }

    [Fact]
    public async Task Event_RepeatedState_AppliedWithoutMovingCounters()
    {
        var world = await ConfiguredSlotAsync();

        var first = await OccupancyScript.ApplyEventAsync(Db, Change(world.SlotId, "occupied", T0), Ct);
        var second = await OccupancyScript.ApplyEventAsync(Db, Change(world.SlotId, "occupied", T0 + 1), Ct);
        var free = await OccupancyScript.ApplyEventAsync(Db, Change(world.SlotId, "free", T0 + 2), Ct);
        var freeAgain = await OccupancyScript.ApplyEventAsync(Db, Change(world.SlotId, "free", T0 + 3), Ct);

        Assert.Equal([OccupancyScriptResult.Changed, OccupancyScriptResult.Applied, OccupancyScriptResult.Changed, OccupancyScriptResult.Applied], [first, second, free, freeAgain]);
        Assert.Equal(1, await RedisState.FreeAsync(Db, "park", world.ParkId, "Car"));
        Assert.Equal(1, await RedisState.FreeAsync(Db, "zone", world.ZoneId, "Car"));
    }

    [Fact]
    public async Task Event_SlotWithoutConfiguration_StoresStateAndCountsOnceConfigured()
    {
        var slotId = Guid.CreateVersion7();
        var (parkId, zoneId) = (Guid.CreateVersion7(), Guid.CreateVersion7());

        var result = await OccupancyScript.ApplyEventAsync(Db, Change(slotId, "free", T0), Ct);
        Assert.Equal(OccupancyScriptResult.Applied, result);
        Assert.Equal(0, await RedisState.FreeAsync(Db, "park", parkId, "Car"));

        await OccupancyScript.ApplySlotAsync(Db, new SlotConfiguration(slotId, 1, parkId, "Car", true), Ct);
        Assert.Equal(1, await RedisState.FreeAsync(Db, "park", parkId, "Car"));
        Assert.Equal(0, await RedisState.FreeAsync(Db, "zone", zoneId, "Car"));

        await OccupancyScript.ApplyParkAsync(Db, Park(parkId, 1, zoneId), Ct);
        Assert.Equal(1, await RedisState.FreeAsync(Db, "zone", zoneId, "Car"));
    }

    [Fact]
    public async Task Slot_OlderOrEqualVersion_IsStaleAndIgnored()
    {
        var world = await ConfiguredSlotAsync();
        var otherPark = Guid.CreateVersion7();

        var equal = await OccupancyScript.ApplySlotAsync(Db, new SlotConfiguration(world.SlotId, 1, otherPark, "Van", false), Ct);
        await OccupancyScript.ApplySlotAsync(Db, new SlotConfiguration(world.SlotId, 3, world.ParkId, "Van", true), Ct);
        var older = await OccupancyScript.ApplySlotAsync(Db, new SlotConfiguration(world.SlotId, 2, otherPark, "Car", false), Ct);

        Assert.Equal(OccupancyScriptResult.Stale, equal);
        Assert.Equal(OccupancyScriptResult.Stale, older);
        Assert.Equal(1, await RedisState.FreeAsync(Db, "park", world.ParkId, "Van"));
        Assert.Equal(0, await RedisState.FreeAsync(Db, "park", world.ParkId, "Car"));
        Assert.Equal(0, await RedisState.FreeAsync(Db, "park", otherPark, "Car"));
    }

    [Fact]
    public async Task Slot_DeactivatedThenReactivated_RemovesThenRestoresTheFreeSlot()
    {
        var world = await ConfiguredSlotAsync();

        await OccupancyScript.ApplySlotAsync(Db, new SlotConfiguration(world.SlotId, 2, world.ParkId, "Car", false), Ct);
        var whileInactive = await RedisState.FreeAsync(Db, "park", world.ParkId, "Car");
        await OccupancyScript.ApplySlotAsync(Db, new SlotConfiguration(world.SlotId, 3, world.ParkId, "Car", true), Ct);

        Assert.Equal(0, whileInactive);
        Assert.Equal(1, await RedisState.FreeAsync(Db, "park", world.ParkId, "Car"));
        Assert.Equal(1, await RedisState.FreeAsync(Db, "zone", world.ZoneId, "Car"));
    }

    [Fact]
    public async Task Slot_VehicleTypeAndParkChange_MoveTheContributionAndMembership()
    {
        var world = await ConfiguredSlotAsync();
        var (newPark, newZone) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        await OccupancyScript.ApplyParkAsync(Db, Park(newPark, 1, newZone), Ct);

        await OccupancyScript.ApplySlotAsync(Db, new SlotConfiguration(world.SlotId, 2, world.ParkId, "Van", true), Ct);
        Assert.Equal(0, await RedisState.FreeAsync(Db, "park", world.ParkId, "Car"));
        Assert.Equal(1, await RedisState.FreeAsync(Db, "park", world.ParkId, "Van"));

        await OccupancyScript.ApplySlotAsync(Db, new SlotConfiguration(world.SlotId, 3, newPark, "Van", true), Ct);
        Assert.Equal(0, await RedisState.FreeAsync(Db, "park", world.ParkId, "Van"));
        Assert.Equal(0, await RedisState.FreeAsync(Db, "zone", world.ZoneId, "Van"));
        Assert.Equal(1, await RedisState.FreeAsync(Db, "park", newPark, "Van"));
        Assert.Equal(1, await RedisState.FreeAsync(Db, "zone", newZone, "Van"));
        Assert.False(await Db.SetContainsAsync($"slots:park:{world.ParkId}", world.SlotId.ToString()));
        Assert.True(await Db.SetContainsAsync($"slots:park:{newPark}", world.SlotId.ToString()));
    }

    [Fact]
    public async Task Park_ZoneChange_MovesItsFreeSlotsToTheNewZone()
    {
        var world = await ConfiguredSlotAsync();
        var newZone = Guid.CreateVersion7();

        var result = await OccupancyScript.ApplyParkAsync(Db, Park(world.ParkId, 2, newZone), Ct);

        Assert.Equal(OccupancyScriptResult.Applied, result);
        Assert.Equal(0, await RedisState.FreeAsync(Db, "zone", world.ZoneId, "Car"));
        Assert.Equal(1, await RedisState.FreeAsync(Db, "zone", newZone, "Car"));
        Assert.Equal(1, await RedisState.FreeAsync(Db, "park", world.ParkId, "Car"));
    }

    [Fact]
    public async Task Park_StoresAttributesOperatorSetAndPosition()
    {
        var (parkId, zoneId, firstOperator, secondOperator) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());

        await OccupancyScript.ApplyParkAsync(Db, Park(parkId, 1, zoneId, firstOperator), Ct);
        await OccupancyScript.ApplyParkAsync(Db, Park(parkId, 2, zoneId, secondOperator), Ct);
        var stale = await OccupancyScript.ApplyParkAsync(Db, Park(parkId, 1, Guid.CreateVersion7(), firstOperator), Ct);

        Assert.Equal(OccupancyScriptResult.Stale, stale);
        var park = (await Db.HashGetAllAsync($"park:{parkId}")).ToDictionary(e => e.Name.ToString(), e => e.Value.ToString());
        Assert.Equal(zoneId.ToString(), park["zoneId"]);
        Assert.Equal(secondOperator.ToString(), park["operatorId"]);
        Assert.Equal("Baixa", park["name"]);
        Assert.Equal("120", park["capacity"]);
        Assert.Equal("Garage", park["type"]);
        Assert.Equal("2", park["version"]);
        Assert.False(await Db.SetContainsAsync($"parks:operator:{firstOperator}", parkId.ToString()));
        Assert.True(await Db.SetContainsAsync($"parks:operator:{secondOperator}", parkId.ToString()));
        var position = Assert.Single(await Db.GeoPositionAsync("geo:parks", [parkId.ToString()]));
        Assert.NotNull(position);
        Assert.Equal(-9.1366, position.Value.Longitude, 4);
        Assert.Equal(38.7107, position.Value.Latitude, 4);
    }

    [Fact]
    public async Task Event_AfterScriptCacheFlush_StillRuns()
    {
        var world = await ConfiguredSlotAsync();
        await OccupancyScript.ApplyEventAsync(Db, Change(world.SlotId, "occupied", T0), Ct);
        await using (var admin = await ConnectionMultiplexer.ConnectAsync(redis.ConnectionString + ",allowAdmin=true"))
        {
            await admin.GetServers().Single().ScriptFlushAsync();
        }

        var result = await OccupancyScript.ApplyEventAsync(Db, Change(world.SlotId, "free", T0 + 1), Ct);

        Assert.Equal(OccupancyScriptResult.Changed, result);
    }

    private static OccupancyChange Change(Guid slotId, string type, long occurredAtMs) =>
        new(slotId, Guid.CreateVersion7(), type, occurredAtMs);

    internal static ParkConfiguration Park(Guid parkId, long version, Guid zoneId, Guid? operatorId = null) =>
        new(parkId, version, zoneId, operatorId ?? Guid.Empty, "Baixa", 120, "Garage", 38.7107, -9.1366);

    /// <summary>A park in a zone and an active Car slot in it, with no events (so it counts as free).</summary>
    private async Task<(Guid SlotId, Guid ParkId, Guid ZoneId)> ConfiguredSlotAsync()
    {
        var (slotId, parkId, zoneId) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        await OccupancyScript.ApplyParkAsync(Db, Park(parkId, 1, zoneId), Ct);
        await OccupancyScript.ApplySlotAsync(Db, new SlotConfiguration(slotId, 1, parkId, "Car", true), Ct);
        return (slotId, parkId, zoneId);
    }

    private async Task AssertSlotAsync(Guid slotId, string state, OccupancyChange expected)
    {
        var slot = await RedisState.SlotAsync(Db, slotId);
        Assert.Equal(state, slot["state"]);
        Assert.Equal(expected.EventId.ToString(), slot["eventId"]);
        Assert.Equal(expected.OccurredAtMs.ToString(System.Globalization.CultureInfo.InvariantCulture), slot["occurredAt"]);
    }
}
