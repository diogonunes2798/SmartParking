namespace Parking.Domain.Tariffs;

/// <summary>
/// Session amount (spec section 9, decisions Q3 and F2-Q3). The real duration is rounded up
/// to whole minutes and split into 24 h periods from the start; each started period pays
/// the hourly price pro rata, clamped to the period minimum and maximum; the sum is rounded
/// to cents with <see cref="MidpointRounding.ToEven"/>.
/// </summary>
public static class TariffCalculator
{
    private const long MinutesPerPeriod = 24 * 60;

    public static decimal Calculate(Tariff tariff, DateTimeOffset startedAt, DateTimeOffset endedAt)
    {
        ArgumentNullException.ThrowIfNull(tariff);
        ArgumentOutOfRangeException.ThrowIfLessThan(endedAt, startedAt);

        var minutes = CeilingMinutes(endedAt - startedAt);
        // The first period starts at startedAt, so even a zero duration has one started period.
        var periods = Math.Max(1, (minutes + MinutesPerPeriod - 1) / MinutesPerPeriod);

        var total = 0m;
        for (var period = 0L; period < periods; period++)
        {
            var periodMinutes = Math.Min(MinutesPerPeriod, minutes - (period * MinutesPerPeriod));
            var amount = tariff.PricePerHour * periodMinutes / 60m;
            total += Math.Clamp(amount, tariff.MinimumPerPeriod, tariff.MaximumPerPeriod);
        }

        return Math.Round(total, 2, MidpointRounding.ToEven);
    }

    private static long CeilingMinutes(TimeSpan duration) =>
        (duration.Ticks + TimeSpan.TicksPerMinute - 1) / TimeSpan.TicksPerMinute;
}
