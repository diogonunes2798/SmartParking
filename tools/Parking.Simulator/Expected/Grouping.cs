namespace Parking.Simulator.Expected;

/// <summary>The period an instant falls in and the key of a slot, shared by the two reports.</summary>
internal static class Grouping
{
    public static DateTimeOffset StartOf(Period period, DateTimeOffset instant)
    {
        var utc = instant.UtcDateTime;
        var day = new DateTimeOffset(utc.Date, TimeSpan.Zero);
        return period switch
        {
            Period.Hour => day.AddHours(utc.Hour),
            Period.Day => day,
            // Monday is 0 days after the start of its week, Sunday is 6.
            Period.Week => day.AddDays(-(((int)utc.DayOfWeek + 6) % 7)),
            Period.Month => day.AddDays(1 - utc.Day),
            _ => throw new ArgumentOutOfRangeException(nameof(period)),
        };
    }

    public static string KeyOf(Dimension dimension, ExpectedSlot slot) => dimension switch
    {
        Dimension.Slot => slot.SlotId.ToString("D"),
        Dimension.Park => slot.ParkId.ToString("D"),
        Dimension.Zone => slot.ZoneId.ToString("D"),
        Dimension.VehicleType => slot.VehicleType,
        _ => throw new ArgumentOutOfRangeException(nameof(dimension)),
    };
}
