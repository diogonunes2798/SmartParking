using System.Globalization;

namespace Parking.Application.Time;

/// <summary>
/// Configuration <c>Clock:Offset</c>, a time span in whole milliseconds such as
/// <c>-100.00:00:00</c>; the system clock when empty or zero. Every host of a run must have the same
/// value. <c>expireAt</c> in MongoDB and token lifetimes do not follow it (mongodb.md; F5-7A).
/// </summary>
public static class ClockSetting
{
    public const string Key = "Clock:Offset";

    public static TimeProvider Create(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return TimeProvider.System;
        }

        // Only the constant format (d.hh:mm:ss.fffffff): "-5" would be read as five days.
        if (!TimeSpan.TryParseExact(value, "c", CultureInfo.InvariantCulture, out var offset)
            || !value.Contains(':', StringComparison.Ordinal)
            || offset.Ticks % TimeSpan.TicksPerMillisecond != 0)
        {
            throw new InvalidOperationException($"{Key} must be a time span in whole milliseconds, e.g. -100.00:00:00; got '{value}'.");
        }

        return offset == TimeSpan.Zero ? TimeProvider.System : new OffsetTimeProvider(offset);
    }
}
