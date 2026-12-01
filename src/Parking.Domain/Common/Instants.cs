namespace Parking.Domain.Common;

/// <summary>Instants are UTC (CLAUDE.md, Tempo).</summary>
internal static class Instants
{
    public static DateTimeOffset RequireUtc(DateTimeOffset instant, string paramName) =>
        instant.Offset == TimeSpan.Zero
            ? instant
            : throw new ArgumentException($"Instants must be UTC; got offset {instant.Offset}.", paramName);
}
