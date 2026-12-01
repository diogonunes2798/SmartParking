namespace Parking.Application.Ingestion;

/// <summary>
/// The body as received, kept for rejected_events: at most the stored prefix, the original
/// length in bytes and whether it was cut.
/// </summary>
public sealed record RawSubmission(string Body, long Length, bool Truncated, DateTimeOffset ReceivedAt);
