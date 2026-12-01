using System.Globalization;
using System.Text.RegularExpressions;

namespace Parking.Api.Features.Occupancy;

/// <summary>
/// <c>occurredAt</c> is ISO 8601 with an explicit offset (<c>Z</c> or <c>±hh:mm</c>). It is
/// converted to UTC and truncated to milliseconds, the precision BSON dates keep, so MongoDB,
/// the stream and the projection agree on the same instant (plan F3 step 4, decision 3a).
/// </summary>
internal static partial class OccurredAtFormat
{
    public static bool TryParse(string? text, out DateTimeOffset instant)
    {
        instant = default;
        if (text is null || !Iso8601WithOffset().IsMatch(text)
            || !DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            return false;
        }

        var ticks = parsed.UtcTicks;
        instant = new DateTimeOffset(ticks - (ticks % TimeSpan.TicksPerMillisecond), TimeSpan.Zero);
        return true;
    }

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d{1,7})?(Z|[+-]\d{2}:\d{2})$", RegexOptions.CultureInvariant)]
    private static partial Regex Iso8601WithOffset();
}
