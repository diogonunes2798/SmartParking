using System.Globalization;
using Parking.Application.Analytics;

namespace Parking.Api.Features.Reports;

/// <summary>Reading of the report parameters: names only, case-insensitive, never enum numbers.</summary>
internal static class ReportParameters
{
    private static readonly string[] Instants = ["yyyy-MM-dd'T'HH:mm:ss'Z'", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'", "yyyy-MM-dd'T'HH:mm:ss'+00:00'"];

    /// <summary>ISO 8601 in UTC: the offset must be written and be zero.</summary>
    public static bool TryUtc(string? text, out DateTimeOffset instant) => DateTimeOffset.TryParseExact(
        text, Instants, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out instant);

    public static bool TryName<T>(string? text, out T value)
        where T : struct, Enum
    {
        var name = Enum.GetNames<T>().FirstOrDefault(candidate => candidate.Equals(text, StringComparison.OrdinalIgnoreCase));
        value = name is null ? default : Enum.Parse<T>(name);
        return name is not null;
    }

    /// <summary>Whether the instant starts a period of the granularity (UTC; ISO weeks start on Monday).</summary>
    public static bool StartsPeriod(DateTimeOffset instant, ReportGranularity granularity) =>
        instant.UtcTicks % TimeSpan.TicksPerHour == 0 && granularity switch
        {
            ReportGranularity.Hour => true,
            ReportGranularity.Day => instant.Hour == 0,
            ReportGranularity.Week => instant.Hour == 0 && instant.DayOfWeek == DayOfWeek.Monday,
            _ => instant.Hour == 0 && instant.Day == 1,
        };

    /// <summary>The query of a request that passed validation.</summary>
    public static ReportQuery ToQuery(this ReportRequest request)
    {
        TryUtc(request.From, out var from);
        TryUtc(request.To, out var to);
        TryName<ReportGranularity>(request.Granularity, out var granularity);
        TryName<ReportGroupBy>(request.GroupBy, out var groupBy);
        return new ReportQuery(from, to, granularity, groupBy);
    }

    public static bool IsCsv(this ReportRequest request) => string.Equals(request.Format, "csv", StringComparison.OrdinalIgnoreCase);

    public static string Name<T>(T value)
        where T : struct, Enum
    {
        var name = value.ToString();
        return char.ToLowerInvariant(name[0]) + name[1..];
    }
}
