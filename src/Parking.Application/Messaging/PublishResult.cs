namespace Parking.Application.Messaging;

/// <summary>How many messages a pass leased and how many the bus accepted.</summary>
public readonly record struct PublishResult(int Leased, int Published)
{
    /// <summary>A full batch went through: more may be waiting.</summary>
    public bool MayHaveMore(int batchSize) => Leased == batchSize && Published == Leased;
}
