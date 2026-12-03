namespace Parking.Simulator.Expected;

/// <summary>
/// The revenue a correct system reports, written from the specification and the decisions (Q3,
/// F2-Q3, F4-D3, F4-D11), not from the prototype's code: minutes are rounded up; each started 24 h
/// from the opening pays the hourly price pro rata, kept between the minimum and the maximum, and a
/// session of no duration pays one period; the total is rounded to cents, half to even; a payment
/// counts in the period of its instant, with the slot's park, zone and vehicle type.
/// </summary>
internal static class ExpectedRevenue
{
    private const int MinutesPerDay = 24 * 60;

    public static decimal Amount(ExpectedTariff tariff, DateTimeOffset startedAt, DateTimeOffset endedAt)
    {
        ArgumentNullException.ThrowIfNull(tariff);

        var left = (endedAt - startedAt).Ticks / TimeSpan.TicksPerMinute;
        if ((endedAt - startedAt).Ticks % TimeSpan.TicksPerMinute != 0)
        {
            left++;
        }

        var total = 0m;
        do
        {
            var minutes = Math.Min(left, MinutesPerDay);
            total += Math.Clamp(tariff.PricePerHour * minutes / 60m, tariff.Minimum, tariff.Maximum);
            left -= minutes;
        }
        while (left > 0);

        return Math.Round(total, 2, MidpointRounding.ToEven);
    }

    public static IReadOnlyList<ExpectedRevenueRow> Rows(
        IReadOnlyList<ExpectedSlot> slots, IReadOnlyList<ExpectedSession> sessions, Period period, Dimension dimension)
    {
        ArgumentNullException.ThrowIfNull(slots);
        ArgumentNullException.ThrowIfNull(sessions);
        var slotOf = slots.ToDictionary(slot => slot.SlotId);

        return
        [
            .. sessions
                .GroupBy(s => (Period: Grouping.StartOf(period, s.PaidAt), Key: Grouping.KeyOf(dimension, slotOf[s.SlotId])))
                .OrderBy(g => g.Key.Period).ThenBy(g => g.Key.Key, StringComparer.Ordinal)
                .Select(g => new ExpectedRevenueRow(
                    g.Key.Period, g.Key.Key, g.Sum(s => Amount(s.Tariff, s.StartedAt, s.EndedAt)), g.Count())),
        ];
    }
}
