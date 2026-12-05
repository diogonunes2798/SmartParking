using System.Globalization;

namespace Parking.Application.Time;

/// <summary>
/// The simulated clock of the report (7.1.3; decision F5-H): the system time plus a fixed offset, so a
/// restored history continues from its own date. Only the wall time moves; timers and timestamps stay
/// those of <see cref="TimeProvider.System"/>. What an engine compares with its own clock (the TTL of
/// <c>expireAt</c>) must keep using the system clock.
/// </summary>
public sealed class OffsetTimeProvider(TimeSpan offset) : TimeProvider
{
    public const string SettingName = "Clock:Offset";

    public TimeSpan Offset { get; } = offset;

    /// <summary>
    /// Reads <c>Clock:Offset</c> in the form <c>[-][d.]hh:mm[:ss]</c>. No value means no offset; a value
    /// that cannot be read stops the host, because a wrong clock can expire the history.
    /// </summary>
    public static OffsetTimeProvider FromSetting(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return new OffsetTimeProvider(TimeSpan.Zero);
        }

        // A number alone would be read as days.
        return value.Contains(':', StringComparison.Ordinal) && TimeSpan.TryParseExact(value, "c", CultureInfo.InvariantCulture, out var offset)
            ? new OffsetTimeProvider(offset)
            : throw new InvalidOperationException($"{SettingName} must be written as [-][d.]hh:mm:ss; got '{value}'.");
    }

    public override DateTimeOffset GetUtcNow() => System.GetUtcNow() + Offset;
}
