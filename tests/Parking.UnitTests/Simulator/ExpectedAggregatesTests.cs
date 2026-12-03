using Parking.Simulator.Expected;
using Parking.Simulator.Generation;

namespace Parking.UnitTests.Simulator;

/// <summary>The reference calculator against values worked out by hand from the spec and decisions.</summary>
public sealed class ExpectedAggregatesTests
{
    private static readonly Guid Park = Guid.Parse("0193a000-0000-7000-8000-0000000000f1");
    private static readonly Guid Zone = Guid.Parse("0193a000-0000-7000-8000-0000000000f2");
    private static readonly ExpectedSlot A = new(Guid.Parse("0193a000-0000-7000-8000-00000000000a"), Park, Zone, "Car", Active: true);
    private static readonly ExpectedSlot B = new(Guid.Parse("0193a000-0000-7000-8000-00000000000b"), Park, Zone, "Van", Active: true);
    private static readonly ExpectedSlot Inactive = new(Guid.Parse("0193a000-0000-7000-8000-00000000000c"), Park, Zone, "Car", Active: false);

    private static readonly ExpectedTariff Tariff = new(PricePerHour: 2.00m, Minimum: 1.00m, Maximum: 15.00m);

    private static DateTimeOffset At(int month, int day, int hour, int minute = 0) => new(2027, month, day, hour, minute, 0, TimeSpan.Zero);

    private static SimulatedEvent Event(ExpectedSlot slot, string type, DateTimeOffset at, string? id = null) =>
        new(id is null ? Guid.CreateVersion7() : Guid.Parse(id), Guid.Empty, slot.SlotId, type, at, "magnetic-v1");

    [Fact]
    public void Occupancy_KnownEvents_FollowsTheConventions()
    {
        var duplicated = Event(A, "free", At(3, 31, 22, 50));
        SimulatedEvent[] events =
        [
            Event(A, "occupied", At(3, 31, 21, 15)),
            Event(A, "free", At(3, 31, 22)),            // exactly on the hour: counts in the new hour
            Event(A, "occupied", At(3, 31, 22, 30)),
            Event(A, "occupied", At(3, 31, 22, 45)),    // repeated state: no transition
            duplicated,
            duplicated,
            // Same millisecond: the greater id wins.
            Event(B, "free", At(3, 31, 23, 30), "11111111-1111-7111-8111-111111111111"),
            Event(B, "occupied", At(3, 31, 23, 30), "eeeeeeee-eeee-7eee-8eee-eeeeeeeeeeee"),
        ];

        var rows = ExpectedOccupancy.Rows([A, B, Inactive], events, until: At(4, 1, 1), Period.Hour, Dimension.Slot);

        Assert.Equal(
            [(At(3, 31, 21), 2700m, 1L), (At(3, 31, 22), 1200m, 3L), (At(3, 31, 23), 0m, 0L), (At(4, 1, 0), 0m, 0L)],
            rows.Where(r => r.Key == A.SlotId.ToString()).Select(r => (r.PeriodStart, r.OccupiedSeconds, r.Transitions)));
        // The history of every slot starts at the hour of the earliest event; B is free until its own.
        Assert.Equal(
            [(At(3, 31, 21), 0m, 0L), (At(3, 31, 22), 0m, 0L), (At(3, 31, 23), 1800m, 1L), (At(4, 1, 0), 3600m, 0L)],
            rows.Where(r => r.Key == B.SlotId.ToString()).Select(r => (r.PeriodStart, r.OccupiedSeconds, r.Transitions)));
        Assert.DoesNotContain(rows, r => r.Key == Inactive.SlotId.ToString());
    }

    [Fact]
    public void Occupancy_ByZonePerWeekAndMonth_DividesTheSumsInUtcPeriods()
    {
        // Wednesday 03-31 and Thursday 04-01 share an ISO week (from Monday 03-29) and not a month.
        SimulatedEvent[] events = [Event(A, "occupied", At(3, 31, 23)), Event(B, "occupied", At(4, 1, 0, 30))];

        var week = ExpectedOccupancy.Rows([A, B], events, At(4, 1, 1), Period.Week, Dimension.Zone);
        var month = ExpectedOccupancy.Rows([A, B], events, At(4, 1, 1), Period.Month, Dimension.Zone);

        Assert.Equal(new ExpectedOccupancyRow(At(3, 29, 0), Zone.ToString(), 9000m, 14400m, 0.625m, 2), Assert.Single(week));
        Assert.Equal(
            [(At(3, 1, 0), 3600m, 7200m), (At(4, 1, 0), 5400m, 7200m)],
            month.Select(r => (r.PeriodStart, r.OccupiedSeconds, r.AvailableSeconds)));
    }

    [Theory]
    // F2-Q3's example: 25 h is a 24 h period at the maximum and one more hour.
    [InlineData("2.00", "1.00", "15.00", 25 * 60 * 60, "17.00")]
    [InlineData("2.00", "1.00", "15.00", 90 * 60, "3.00")]
    [InlineData("2.00", "1.00", "15.00", 0, "1.00")]
    // 61 seconds are 2 started minutes.
    [InlineData("6.00", "0.00", "15.00", 61, "0.20")]
    // 0.105 and 0.175 go to the even cent (Q3).
    [InlineData("2.10", "0.00", "15.00", 3 * 60, "0.10")]
    [InlineData("2.10", "0.00", "15.00", 5 * 60, "0.18")]
    public void Amount_KnownDurations_FollowsTheTariffRules(string price, string minimum, string maximum, int seconds, string expected)
    {
        var invariant = System.Globalization.CultureInfo.InvariantCulture;
        var tariff = new ExpectedTariff(decimal.Parse(price, invariant), decimal.Parse(minimum, invariant), decimal.Parse(maximum, invariant));

        var amount = ExpectedRevenue.Amount(tariff, At(4, 1, 0), At(4, 1, 0).AddSeconds(seconds));

        Assert.Equal(decimal.Parse(expected, invariant), amount);
    }

    [Fact]
    public void Revenue_ByVehicleTypePerDay_CountsAtTheInstantOfPayment()
    {
        ExpectedSession[] sessions =
        [
            new(A.SlotId, Tariff, At(3, 31, 22), At(3, 31, 23, 30), PaidAt: At(4, 1, 0, 5)),
            new(B.SlotId, Tariff, At(4, 1, 8), At(4, 1, 9), PaidAt: At(4, 1, 9)),
        ];

        var rows = ExpectedRevenue.Rows([A, B], sessions, Period.Day, Dimension.VehicleType);

        Assert.Equal(
            [new ExpectedRevenueRow(At(4, 1, 0), "Car", 3.00m, 1), new ExpectedRevenueRow(At(4, 1, 0), "Van", 2.00m, 1)],
            rows);
    }
}
