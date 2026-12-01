namespace Parking.Application.Ingestion;

/// <summary>An entry of rejected_events (spec section 6.2, A4).</summary>
public sealed record RejectedEvent(
    Guid Id,
    DateTimeOffset ReceivedAt,
    string Code,
    IReadOnlyDictionary<string, string[]> Errors,
    string Body,
    long BodyLength,
    bool Truncated);
