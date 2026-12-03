using System.Text.Json;
using Parking.Simulator.Anomalies;
using Parking.Simulator.Generation;
using Parking.Simulator.Profiles;

namespace Parking.UnitTests.Simulator;

public sealed class AnomalyPlannerTests
{
    private static readonly DateTimeOffset Start = new(2027, 1, 4, 0, 0, 0, TimeSpan.Zero);

    private static readonly IReadOnlyList<ProfiledSlot> Slots = ProfiledSlots.Synthetic(seed: 42, count: 500, zones: 3);

    /// <summary>The first 17 000 reports of 500 slots every 30 s.</summary>
    private static List<SimulatedEvent> Events() =>
    [
        .. ProfiledHistory.Events(
            DemandProfiles.Generate(new ProfileOptions(42, Start, 1, 3)),
            Slots,
            new ReportOptions(42, TimeSpan.FromSeconds(30), Duration: TimeSpan.FromMinutes(18))).Take(17_000),
    ];

    private static AnomalyPlan Plan(AnomalyOptions? options = null) => AnomalyPlanner.Plan(Events(), options ?? new AnomalyOptions(Seed: 42));

    [Fact]
    public void Plan_DefaultRates_CountsAreExact()
    {
        var events = Events();

        var plan = Plan();

        Assert.Equal(17_000, events.Count);
        Assert.Equal(17_000, plan.Deliveries.Count(d => d.Kind is DeliveryKind.Valid or DeliveryKind.Late));
        Assert.Equal(170, plan.Deliveries.Count(d => d.Kind == DeliveryKind.Duplicate));
        Assert.Equal(85, plan.Deliveries.Count(d => d.Kind == DeliveryKind.Late));
        Assert.Equal(85, plan.Deliveries.Count(d => d.Kind == DeliveryKind.Invalid));
    }

    [Fact]
    public void Plan_RatesThatDoNotDivide_RoundHalfUp()
    {
        // 16 900 events: 0.5 % is 84.5.
        var plan = AnomalyPlanner.Plan([.. Events().Take(16_900)], new AnomalyOptions(Seed: 42));

        Assert.Equal((169, 85, 85), (plan.Count(DeliveryKind.Duplicate), plan.Count(DeliveryKind.Late), plan.Count(DeliveryKind.Invalid)));
    }

    [Fact]
    public void Plan_EveryEvent_IsDeliveredOnceBesidesItsDuplicate()
    {
        var plan = Plan();

        var valid = plan.Deliveries.Where(d => d.Kind != DeliveryKind.Invalid).GroupBy(d => d.Event.EventId).ToList();

        Assert.Equal(17_000, valid.Count);
        Assert.All(valid, group => Assert.InRange(group.Count(), 1, 2));
        Assert.All(valid.Where(g => g.Count() == 2), group => Assert.Equal(DeliveryKind.Duplicate, group.Last().Kind));
    }

    /// <summary>Counted from the delivery order alone: a first delivery older than one already sent for its slot.</summary>
    [Fact]
    public void Plan_OutOfOrder_InvertsExactlyThatManyEventsPerSlot()
    {
        var plan = Plan();

        var newest = new Dictionary<Guid, DateTimeOffset>();
        var inversions = 0;
        foreach (var delivery in plan.Deliveries.Where(d => d.Kind is DeliveryKind.Valid or DeliveryKind.Late))
        {
            if (newest.TryGetValue(delivery.Event.SlotId, out var latest) && delivery.Event.OccurredAt < latest)
            {
                inversions++;
            }
            else
            {
                newest[delivery.Event.SlotId] = delivery.Event.OccurredAt;
            }
        }

        Assert.Equal(85, inversions);
    }

    [Fact]
    public void Plan_InvalidMessages_CoverEveryKindWithoutReusingEventIds()
    {
        var plan = Plan();
        var invalid = plan.Deliveries.Where(d => d.Kind == DeliveryKind.Invalid).ToList();

        Assert.Equal(Enum.GetValues<InvalidKind>(), invalid.Select(d => d.Invalid!.Value).Distinct().Order());
        var validIds = plan.Deliveries.Where(d => d.Kind != DeliveryKind.Invalid).Select(d => d.Event.EventId).ToHashSet();
        Assert.DoesNotContain(invalid, d => validIds.Contains(d.Event.EventId));
    }

    [Fact]
    public void Body_EachInvalidKind_IsBrokenInThatWayOnly()
    {
        var invalid = Plan().Deliveries.Where(d => d.Kind == DeliveryKind.Invalid).DistinctBy(d => d.Invalid).ToDictionary(d => d.Invalid!.Value);
        var slotIds = Slots.Select(s => s.Slot.SlotId).ToHashSet();
        var sensorOf = Slots.ToDictionary(s => s.Slot.SlotId, s => s.Slot.SensorId);

        JsonElement Parse(InvalidKind kind) => JsonDocument.Parse(DeliveryBody.Write(invalid[kind], TimeSpan.Zero)).RootElement;

        Assert.ThrowsAny<JsonException>(() => Parse(InvalidKind.MalformedJson));
        Assert.False(Parse(InvalidKind.MissingField).TryGetProperty("slotId", out _));
        Assert.Equal("busy", Parse(InvalidKind.InvalidType).GetProperty("type").GetString());
        Assert.DoesNotContain(Parse(InvalidKind.UnknownSlot).GetProperty("slotId").GetGuid(), slotIds);
        var wrong = Parse(InvalidKind.SensorNotActive);
        Assert.NotEqual(sensorOf[wrong.GetProperty("slotId").GetGuid()], wrong.GetProperty("sensorId").GetGuid());
    }

    [Fact]
    public void Body_Shifted_MovesTheInstantOnly()
    {
        var delivery = Plan().Deliveries.First(d => d.Kind == DeliveryKind.Valid);

        var body = JsonDocument.Parse(DeliveryBody.Write(delivery, TimeSpan.FromDays(10))).RootElement;

        Assert.Equal(delivery.Event.OccurredAt.AddDays(10), body.GetProperty("occurredAt").GetDateTimeOffset());
        Assert.Equal(delivery.Event.EventId, body.GetProperty("eventId").GetGuid());
    }

    [Fact]
    public void Plan_SameSeed_ProducesTheSameDeliveries()
    {
        static string Text(AnomalyPlan plan) => string.Join('\n', plan.Deliveries.Select(d => $"{d.Kind} {DeliveryBody.Write(d, TimeSpan.Zero)}"));

        Assert.Equal(Text(Plan()), Text(Plan()));
        Assert.NotEqual(Text(Plan()), Text(Plan(new AnomalyOptions(Seed: 43))));
    }

    [Fact]
    public void Plan_NoSlotReportsTwice_ThrowsBecauseNothingCanBeInverted()
    {
        var once = Events().DistinctBy(e => e.SlotId).ToList();

        Assert.Throws<InvalidOperationException>(() => AnomalyPlanner.Plan(once, new AnomalyOptions(Seed: 42)));
    }

    [Fact]
    public void WithNewSensors_AddsReportsOfTheNewTypeFromThatInstant()
    {
        var profile = DemandProfiles.Generate(new ProfileOptions(42, Start, 1, 3));
        var added = ProfiledSlots.Synthetic(seed: 7, count: 1, zones: 3);
        var from = Start.AddMinutes(5);

        var events = LoadStream.WithNewSensors(
            Events(), profile, added, new ReportOptions(42, TimeSpan.FromSeconds(30), Duration: TimeSpan.FromMinutes(17)), from);

        var fresh = events.Where(e => e.SensorType == LoadStream.NewSensorType).ToList();
        Assert.InRange(fresh.Count, 23, 24);
        Assert.All(fresh, e => Assert.True(e.OccurredAt >= from && e.SlotId == added[0].Slot.SlotId));
        Assert.Equal(17_000 + fresh.Count, events.Count);
        Assert.Equal(events.Select(e => e.OccurredAt).Order(), events.Select(e => e.OccurredAt));
        var body = DeliveryBody.Write(new Delivery(DeliveryKind.Valid, fresh[0], null), TimeSpan.Zero);
        Assert.True(JsonDocument.Parse(body).RootElement.GetProperty("metadata").TryGetProperty("co2Ppm", out _));
    }
}
