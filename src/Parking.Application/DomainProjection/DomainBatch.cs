namespace Parking.Application.DomainProjection;

/// <summary>Entries read from the domain stream: the readable ones and the ids of those that are not.</summary>
public sealed record DomainBatch(IReadOnlyList<DomainStreamMessage> Messages, IReadOnlyList<string> MalformedIds)
{
    public int Count => Messages.Count + MalformedIds.Count;
}
