extern alias simulator;

using System.Globalization;
using Parking.Infrastructure.Redis.Occupancy;
using Parking.IntegrationTests.Fixtures;
using simulator::Parking.Simulator.Generation;
using StackExchange.Redis;

namespace Parking.IntegrationTests.Redis;

/// <summary>
/// Properties of the Lua script (F3-LUA, advisor points 1 and 2): the final state does not depend
/// on the order of event, slot and park operations; the counters always equal what the slot
/// hashes imply and are never negative; and the script orders events exactly as the simulator's
/// <c>EventOrder</c>, which A3 relies on.
/// </summary>
[Trait("Category", "Integration")]
public sealed class OccupancyScriptPropertyTests(RedisFixture redis)
{
    private const long T = 1_798_000_000_000;
    private static readonly string[] VehicleTypes = ["Car", "Van", "Moto"];
    private static readonly string[] Parks = ["P1", "P2"];
    private static readonly string[] Zones = ["Z1", "Z2", "Z3"];

    private IDatabase Db => redis.Connection.GetDatabase();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Operations_AnyPermutation_SameFinalStateAndConsistentCounters()
    {
        var random = new Random(20261201);
        string? reference = null;

        for (var permutation = 0; permutation < 200; permutation++)
        {
            var world = new World();
            var operations = Operations(world).OrderBy(_ => random.Next()).ToList();
            var checkEveryStep = permutation < 20;

            foreach (var operation in operations)
            {
                await operation(Db);
                if (checkEveryStep)
                {
                    await AssertCountersConsistentAsync(world);
                }
            }

            await AssertCountersConsistentAsync(world);
            var snapshot = await SnapshotAsync(world);
            reference ??= snapshot;
            Assert.Equal(reference, snapshot);
        }

        // The expected end state, worked out by hand from the operations below.
        Assert.Equal(
            "S1:occupied@3:ev-S1-occ3:-/-/-|S2:occupied@2:ev-S2-occ2:-/-/-|S3:free@3:tie-larger:P2/Z3/Moto|P1:0,0,0|P2:0,0,1|Z1:0,0,0|Z2:0,0,0|Z3:0,0,1",
            reference);
    }

    [Fact]
    public async Task Events_FromSimulatorWithTie_FinalStateMatchesEventOrder()
    {
        var slots = Enumerable.Range(0, 5).Select(_ => new SimulatedSlot(Guid.CreateVersion7(), Guid.CreateVersion7())).ToList();
        var options = new SimulationOptions(77, DateTimeOffset.UnixEpoch.AddMilliseconds(T), 30, TimeSpan.FromMinutes(30), 0.3, 0.3, TimeSpan.FromMinutes(60), 0.2);
        var result = OccupancySimulation.Generate(slots, options);

        // A tie on the latest instant of slot 0, delivered larger id first.
        var tieAt = result.Deliveries.Where(e => e.SlotId == slots[0].SlotId).Max(e => e.OccurredAt).AddMilliseconds(1);
        var ids = new[] { Guid.CreateVersion7(), Guid.CreateVersion7() }.OrderBy(id => id.ToString("D"), StringComparer.Ordinal).ToArray();
        var smaller = new SimulatedEvent(ids[0], slots[0].SensorId, slots[0].SlotId, "occupied", tieAt, "magnetic-v1");
        var larger = new SimulatedEvent(ids[1], slots[0].SensorId, slots[0].SlotId, "free", tieAt, "magnetic-v1");
        var deliveries = result.Deliveries.Append(larger).Append(smaller).ToList();

        foreach (var delivered in deliveries)
        {
            await OccupancyScript.ApplyEventAsync(
                Db, new OccupancyChange(delivered.SlotId, delivered.EventId, delivered.Type, delivered.OccurredAt.ToUnixTimeMilliseconds()), Ct);
        }

        foreach (var slot in slots)
        {
            var expected = deliveries.Where(e => e.SlotId == slot.SlotId).DistinctBy(e => e.EventId)
                .Aggregate((best, next) => EventOrder.Compare(next, best) > 0 ? next : best);
            var stored = await RedisState.SlotAsync(Db, slot.SlotId);
            Assert.Equal(expected.Type, stored["state"]);
            Assert.Equal(expected.EventId.ToString(), stored["eventId"]);
            Assert.Equal(expected.OccurredAt.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture), stored["occurredAt"]);
        }

        Assert.Equal(larger.EventId.ToString(), (await RedisState.SlotAsync(Db, slots[0].SlotId))["eventId"]);
    }

    /// <summary>
    /// Two parks (P1 moves from zone Z1 to Z2), three slots and their events. S1 changes type and
    /// moves to P2; S2 is deactivated; S3 ends on a tie that the larger event id (free) wins.
    /// </summary>
    private static IEnumerable<Func<IDatabase, Task>> Operations(World w)
    {
        Func<IDatabase, Task> Park(string park, long version, string zone) =>
            db => OccupancyScript.ApplyParkAsync(db, OccupancyScriptTests.Park(w.Id(park), version, w.Id(zone)), Ct);
        Func<IDatabase, Task> Slot(string slot, long version, string park, string type, bool active) =>
            db => OccupancyScript.ApplySlotAsync(db, new SlotConfiguration(w.Id(slot), version, w.Id(park), type, active), Ct);
        Func<IDatabase, Task> Event(string slot, string label, string state, long at) =>
            db => OccupancyScript.ApplyEventAsync(db, new OccupancyChange(w.Id(slot), w.Id(label), state, T + at), Ct);

        return
        [
            Park("P1", 1, "Z1"), Park("P1", 2, "Z2"), Park("P2", 1, "Z3"),
            Slot("S1", 1, "P1", "Car", true), Slot("S1", 2, "P1", "Van", true), Slot("S1", 3, "P2", "Van", true),
            Slot("S2", 1, "P1", "Car", true), Slot("S2", 2, "P1", "Car", false),
            Slot("S3", 1, "P2", "Moto", true),
            Event("S1", "ev-S1-occ1", "occupied", 1), Event("S1", "ev-S1-free2", "free", 2), Event("S1", "ev-S1-free2", "free", 2), Event("S1", "ev-S1-occ3", "occupied", 3),
            Event("S2", "ev-S2-free1", "free", 1), Event("S2", "ev-S2-occ2", "occupied", 2),
            Event("S3", "ev-S3-occ1", "occupied", 1), Event("S3", "ev-S3-free2", "free", 2),
            Event("S3", "tie-smaller", "occupied", 3), Event("S3", "tie-larger", "free", 3),
        ];
    }

    /// <summary>Slot states (with ids mapped back to labels) and every counter of the world.</summary>
    private async Task<string> SnapshotAsync(World w)
    {
        var parts = new List<string>();
        foreach (var slot in new[] { "S1", "S2", "S3" })
        {
            var hash = await RedisState.SlotAsync(Db, w.Id(slot));
            string Label(string field) => hash.TryGetValue(field, out var value) ? w.Label(value) : "-";
            var at = long.Parse(hash["occurredAt"], CultureInfo.InvariantCulture) - T;
            var type = hash.TryGetValue("cType", out var counted) ? counted : "-";
            parts.Add($"{slot}:{hash["state"]}@{at}:{Label("eventId")}:{Label("cPark")}/{Label("cZone")}/{type}");
        }

        foreach (var (scope, label) in new[] { ("park", "P1"), ("park", "P2"), ("zone", "Z1"), ("zone", "Z2"), ("zone", "Z3") })
        {
            var counts = new List<long>();
            foreach (var vehicleType in VehicleTypes)
            {
                counts.Add(await RedisState.FreeAsync(Db, scope, w.Id(label), vehicleType));
            }

            parts.Add($"{label}:{string.Join(',', counts)}");
        }

        return string.Join('|', parts);
    }

    /// <summary>
    /// The C1 invariant: each counter equals the number of slots that are configured, active and
    /// free (a slot without events is free) in that park, and in the park's current zone; none is negative.
    /// </summary>
    private async Task AssertCountersConsistentAsync(World w)
    {
        var expected = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var slot in new[] { "S1", "S2", "S3" })
        {
            var hash = await RedisState.SlotAsync(Db, w.Id(slot));
            var free = !hash.TryGetValue("state", out var state) || state == "free";
            if (!hash.TryGetValue("parkId", out var parkId) || hash["active"] != "1" || !free)
            {
                continue;
            }

            Add($"free:park:{parkId}/{hash["vehicleType"]}");
            var zone = await Db.HashGetAsync($"park:{parkId}", "zoneId");
            if (!zone.IsNull)
            {
                Add($"free:zone:{zone}/{hash["vehicleType"]}");
            }
        }

        foreach (var key in Parks.Select(p => $"free:park:{w.Id(p)}").Concat(Zones.Select(z => $"free:zone:{w.Id(z)}")))
        {
            foreach (var vehicleType in VehicleTypes)
            {
                var actual = await Db.HashGetAsync(key, vehicleType);
                var value = actual.IsNull ? 0 : (long)actual;
                Assert.True(value >= 0, $"{key}/{vehicleType} is negative: {value}");
                Assert.Equal(expected.GetValueOrDefault($"{key}/{vehicleType}"), value);
            }
        }

        void Add(string key) => expected[key] = expected.GetValueOrDefault(key) + 1;
    }

    /// <summary>Fresh ids for every label, so each permutation runs in its own key space.</summary>
    private sealed class World
    {
        private readonly Dictionary<string, Guid> ids = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> labels = new(StringComparer.Ordinal);

        public World()
        {
            // The tie must be won by "tie-larger", so its id must sort after "tie-smaller"'s.
            var pair = new[] { Guid.CreateVersion7(), Guid.CreateVersion7() }.OrderBy(id => id.ToString("D"), StringComparer.Ordinal).ToArray();
            Register("tie-smaller", pair[0]);
            Register("tie-larger", pair[1]);
        }

        public Guid Id(string label)
        {
            if (!ids.TryGetValue(label, out var id))
            {
                id = Guid.CreateVersion7();
                Register(label, id);
            }

            return id;
        }

        public string Label(string value) => labels.TryGetValue(value, out var label) ? label : value;

        private void Register(string label, Guid id)
        {
            ids[label] = id;
            labels[id.ToString()] = label;
        }
    }
}
