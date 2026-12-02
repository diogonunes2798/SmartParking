using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Parking.Api.Features.Reports;

/// <summary>
/// The CSV export (RF-05): invariant numbers, UTC instants, CRLF lines (RFC 4180). The values are
/// instants, ids, vehicle type names and numbers, so no field needs quoting.
/// </summary>
internal static class ReportCsv
{
    public static FileContentHttpResult File<T>(string name, string header, IReadOnlyList<T> rows, Func<T, FormattableString> line)
    {
        var csv = new StringBuilder(header).Append("\r\n");
        foreach (var row in rows)
        {
            csv.Append(FormattableString.Invariant(line(row))).Append("\r\n");
        }

        return TypedResults.File(Encoding.UTF8.GetBytes(csv.ToString()), "text/csv; charset=utf-8", name);
    }

    public static string Instant(DateTimeOffset instant) => instant.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
}
