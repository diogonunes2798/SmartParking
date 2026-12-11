namespace Parking.Infrastructure.Mongo.Monolithic;

/// <summary>The periods of the summaries, cut in UTC; a week starts on Monday.</summary>
internal static class PeriodStarts
{
    public static DateTime Of(string level, DateTimeOffset instant)
    {
        var utc = instant.UtcDateTime;
        var day = DateTime.SpecifyKind(utc.Date, DateTimeKind.Utc);
        return level switch
        {
            "hour" => day.AddHours(utc.Hour),
            "day" => day,
            "week" => day.AddDays(-(((int)day.DayOfWeek + 6) % 7)),
            "month" => new DateTime(utc.Year, utc.Month, 1, 0, 0, 0, DateTimeKind.Utc),
            _ => throw new ArgumentOutOfRangeException(nameof(level), level, "Unknown period."),
        };
    }

    public static DateTime Next(string level, DateTime start) => level switch
    {
        "hour" => start.AddHours(1),
        "day" => start.AddDays(1),
        "week" => start.AddDays(7),
        "month" => start.AddMonths(1),
        _ => throw new ArgumentOutOfRangeException(nameof(level), level, "Unknown period."),
    };
}
