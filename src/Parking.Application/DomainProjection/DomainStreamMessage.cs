using System.Globalization;

namespace Parking.Application.DomainProjection;

/// <summary>A well-formed entry of the domain stream, as the outbox publisher wrote it (F2-PUBLISHER).</summary>
public sealed record DomainStreamMessage(string EntryId, Guid MessageId, string Type, string Payload, DateTimeOffset OccurredAt)
{
    /// <summary>The time part (ms) of the stream entry id, "ms-sequence".</summary>
    public long StreamMs => long.Parse(EntryId.AsSpan(0, EntryId.IndexOf('-', StringComparison.Ordinal)), CultureInfo.InvariantCulture);
}
