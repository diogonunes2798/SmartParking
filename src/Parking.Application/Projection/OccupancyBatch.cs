namespace Parking.Application.Projection;

/// <summary>
/// Entries read from the stream: the well-formed ones, and the ids of those that could not be
/// read as an event (malformed, or trimmed before their payload was read).
/// </summary>
public sealed record OccupancyBatch(IReadOnlyList<OccupancyStreamMessage> Messages, IReadOnlyList<string> MalformedIds)
{
    public static OccupancyBatch Empty { get; } = new([], []);

    public int Count => Messages.Count + MalformedIds.Count;
}
