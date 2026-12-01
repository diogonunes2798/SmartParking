using Parking.Simulator.Generation;

namespace Parking.UnitTests.Simulator;

public sealed class OccupancySimulationTests
{
    private static readonly DateTimeOffset Start = new(2027, 1, 4, 0, 0, 0, TimeSpan.Zero);

    private static readonly IReadOnlyList<SimulatedSlot> Slots =
    [
        new(Guid.Parse("0193a000-0000-7000-8000-000000000001"), Guid.Parse("0193a000-0000-7000-8000-0000000000a1")),
        new(Guid.Parse("0193a000-0000-7000-8000-000000000002"), Guid.Parse("0193a000-0000-7000-8000-0000000000a2")),
        new(Guid.Parse("0193a000-0000-7000-8000-000000000003"), Guid.Parse("0193a000-0000-7000-8000-0000000000a3")),
    ];

    private static SimulationOptions Options(
        int seed, int eventsPerSlot = 20, double duplicateRate = 0.2, double reorderRate = 0.2, double repeatRate = 0.1, int reorderWindowMinutes = 5) =>
        new(seed, Start, eventsPerSlot, TimeSpan.FromMinutes(30), duplicateRate, reorderRate, TimeSpan.FromMinutes(reorderWindowMinutes), repeatRate);

    [Fact]
    public void Generate_SameSeed_ProducesIdenticalOutput()
    {
        var first = OccupancySimulation.Generate(Slots, Options(seed: 42));
        var second = OccupancySimulation.Generate(Slots, Options(seed: 42));

        Assert.Equal(SimulationWriter.ToNdjson(first.Deliveries), SimulationWriter.ToNdjson(second.Deliveries));
        Assert.Equal(SimulationWriter.ToJson(first.Expected), SimulationWriter.ToJson(second.Expected));
    }

    [Fact]
    public void Generate_DifferentSeeds_ProduceDifferentEvents()
    {
        var first = OccupancySimulation.Generate(Slots, Options(seed: 42));
        var second = OccupancySimulation.Generate(Slots, Options(seed: 43));

        Assert.NotEqual(SimulationWriter.ToNdjson(first.Deliveries), SimulationWriter.ToNdjson(second.Deliveries));
    }

    [Fact]
    public void Generate_Seed42_MatchesRecordedHash()
    {
        // Pins the generator: any change to the algorithm or the output format changes this hash
        // and breaks reproducibility of recorded runs (results/ store the seed, not the events).
        var result = OccupancySimulation.Generate(Slots, Options(seed: 42));

        var hash = SimulationWriter.Sha256(SimulationWriter.ToNdjson(result.Deliveries));

        Assert.Equal(RecordedHashes.Seed42, hash);
    }

    [Fact]
    public void Generate_EventIds_AreVersion8WithRfcVariant()
    {
        var result = OccupancySimulation.Generate(Slots, Options(seed: 7));

        Assert.All(result.Deliveries, delivered =>
        {
            var text = delivered.EventId.ToString("D");
            Assert.Equal('8', text[14]);
            Assert.Contains(text[19], "89ab");
        });
    }

    [Fact]
    public void Generate_Expected_IsLatestEventPerSlotByOccurredAtThenEventId()
    {
        var result = OccupancySimulation.Generate(Slots, Options(seed: 11));

        foreach (var slot in Slots)
        {
            var latest = result.Deliveries
                .Where(e => e.SlotId == slot.SlotId)
                .DistinctBy(e => e.EventId)
                .OrderBy(e => e.OccurredAt)
                .ThenBy(e => e.EventId.ToString("D"), StringComparer.Ordinal)
                .Last();

            var expected = result.Expected[slot.SlotId];

            Assert.Equal(latest.Type, expected.State);
            Assert.Equal(latest.EventId, expected.EventId);
            Assert.Equal(latest.OccurredAt, expected.OccurredAt);
        }
    }

    [Fact]
    public void Generate_NoEvents_ExpectsEverySlotFree()
    {
        var result = OccupancySimulation.Generate(Slots, Options(seed: 1, eventsPerSlot: 0));

        Assert.Empty(result.Deliveries);
        Assert.All(Slots, slot =>
        {
            var expected = result.Expected[slot.SlotId];
            Assert.Equal(OccupancyStates.Free, expected.State);
            Assert.Null(expected.EventId);
            Assert.Null(expected.OccurredAt);
        });
    }

    [Fact]
    public void Generate_FullDuplicateRate_DeliversEveryEventTwice()
    {
        var result = OccupancySimulation.Generate(Slots, Options(seed: 5, duplicateRate: 1.0));

        var counts = result.Deliveries.GroupBy(e => e.EventId).Select(g => g.Count()).ToList();

        Assert.Equal(Slots.Count * 20, counts.Count);
        Assert.All(counts, count => Assert.Equal(2, count));
    }

    [Fact]
    public void Generate_NoPerturbation_DeliversInOccurredAtOrderOnce()
    {
        var result = OccupancySimulation.Generate(Slots, Options(seed: 5, duplicateRate: 0, reorderRate: 0));

        Assert.Equal(result.Deliveries.Count, result.Deliveries.DistinctBy(e => e.EventId).Count());
        Assert.Equal(result.Deliveries.OrderBy(e => e.OccurredAt).Select(e => e.EventId), result.Deliveries.Select(e => e.EventId));
    }

    [Fact]
    public void Generate_ReorderRate_DeliversSomeSlotEventsOutOfOrder()
    {
        // A window longer than the mean dwell, so delayed events overtake the slot's next event.
        var result = OccupancySimulation.Generate(Slots, Options(seed: 9, duplicateRate: 0, reorderRate: 0.5, reorderWindowMinutes: 60));

        var outOfOrder = Slots.Any(slot =>
        {
            var times = result.Deliveries.Where(e => e.SlotId == slot.SlotId).Select(e => e.OccurredAt).ToList();
            return times.Zip(times.Skip(1)).Any(pair => pair.Second < pair.First);
        });

        Assert.True(outOfOrder);
    }

    [Fact]
    public void Generate_RepeatRate_EmitsConsecutiveEventsWithSameState()
    {
        var result = OccupancySimulation.Generate(Slots, Options(seed: 3, duplicateRate: 0, reorderRate: 0, repeatRate: 0.5));

        var repeated = Slots.Any(slot =>
        {
            var types = result.Deliveries.Where(e => e.SlotId == slot.SlotId).Select(e => e.Type).ToList();
            return types.Zip(types.Skip(1)).Any(pair => pair.First == pair.Second);
        });

        Assert.True(repeated);
    }

    [Fact]
    public void ToNdjson_Event_UsesApiContractWithUtcMilliseconds()
    {
        var result = OccupancySimulation.Generate(Slots.Take(1).ToList(), Options(seed: 2, eventsPerSlot: 1, duplicateRate: 0, reorderRate: 0));

        var line = SimulationWriter.ToNdjson(result.Deliveries).TrimEnd('\n');

        Assert.Matches(
            "^\\{\"eventId\":\"[0-9a-f-]{36}\",\"sensorId\":\"0193a000-0000-7000-8000-0000000000a1\",\"slotId\":\"0193a000-0000-7000-8000-000000000001\",\"type\":\"occupied\",\"occurredAt\":\"2027-01-0\\dT\\d\\d:\\d\\d:\\d\\d\\.\\d{3}Z\",\"sensorType\":\"magnetic-v1\"\\}$",
            line);
    }
}
