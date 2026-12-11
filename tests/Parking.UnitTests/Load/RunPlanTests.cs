using System.Net;
using Parking.LoadTests;
using Parking.Simulator.Anomalies;

namespace Parking.UnitTests.Load;

public sealed class RunPlanTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 6, 6, 0, 0, TimeSpan.Zero);

    private static readonly IReadOnlyList<LoadSlot> Slots =
    [
        .. Enumerable.Range(0, 300).Select(i => new LoadSlot(Guid.CreateVersion7(), Guid.CreateVersion7(), i % 3)),
    ];

    private static RunPlan Plan(DateTimeOffset? start = null, int seed = 42) =>
        RunPlan.Build(seed, Slots, eventsPerSecond: 10m, runLength: TimeSpan.FromMinutes(5), start ?? Start);

    [Fact]
    public void Build_Run_StartsAtTheGivenInstantAndFillsTheLength()
    {
        var plan = Plan();

        var times = plan.Deliveries
            .Where(d => d.Kind == DeliveryKind.Valid)
            .Select(d => DateTimeOffset.Parse(Field(d.Body, "occurredAt"), null, System.Globalization.DateTimeStyles.AssumeUniversal))
            .ToList();

        Assert.True(times.Min() >= Start);
        Assert.True(times.Min() < Start.AddSeconds(5));
        Assert.True(times.Max() >= Start.AddMinutes(5));
    }

    [Fact]
    public void Build_Run_ShareOfEachKindFollowsTheDefaults()
    {
        var plan = Plan();

        var events = plan.Count(DeliveryKind.Valid) + plan.Count(DeliveryKind.Late);
        Assert.Equal(events / 100, plan.Count(DeliveryKind.Duplicate));
        Assert.Equal((int)Math.Round(events * 0.005, MidpointRounding.AwayFromZero), plan.Count(DeliveryKind.Late));
        Assert.Equal(plan.Count(DeliveryKind.Late), plan.Count(DeliveryKind.Invalid));
    }

    [Fact]
    public void Build_Run_DeliveriesPerEventCountsWhatGoesOnTopOfTheAcceptedEvents()
    {
        var plan = Plan();

        var events = plan.Count(DeliveryKind.Valid) + plan.Count(DeliveryKind.Late);
        Assert.Equal((double)plan.Deliveries.Count / events, plan.DeliveriesPerEvent);
        Assert.Equal(1.015, plan.DeliveriesPerEvent, 3);
    }

    [Fact]
    public void Build_Run_EachKindOwesItsStatus()
    {
        var plan = Plan();

        Assert.All(plan.Deliveries.Where(d => d.Kind is DeliveryKind.Valid or DeliveryKind.Late), d => Assert.Equal(HttpStatusCode.Accepted, d.Expected));
        Assert.All(plan.Deliveries.Where(d => d.Kind == DeliveryKind.Duplicate), d => Assert.Equal(HttpStatusCode.OK, d.Expected));
        Assert.All(plan.Deliveries.Where(d => d.Kind == DeliveryKind.Invalid), d => Assert.Equal(HttpStatusCode.BadRequest, d.Expected));
    }

    [Fact]
    public void Build_SameInputs_SameHash() => Assert.Equal(Plan().Sha256, Plan().Sha256);

    [Fact]
    public void Build_OtherSeedOrStart_OtherHash()
    {
        var plan = Plan();

        Assert.NotEqual(plan.Sha256, Plan(seed: 43).Sha256);
        Assert.NotEqual(plan.Sha256, Plan(Start.AddHours(1)).Sha256);
    }

    [Fact]
    public void Build_NoSlots_Refuses() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => RunPlan.Build(1, [], 10m, TimeSpan.FromMinutes(1), Start));

    private static string Field(string body, string name) =>
        System.Text.Json.JsonDocument.Parse(body).RootElement.GetProperty(name).GetString()!;
}
