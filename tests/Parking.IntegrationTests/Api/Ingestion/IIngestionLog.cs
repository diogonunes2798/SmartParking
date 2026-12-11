namespace Parking.IntegrationTests.Api.Ingestion;

/// <summary>What a variant kept of the events posted, as the shared ingestion scenarios read it.</summary>
public interface IIngestionLog
{
    Task<LoggedEvent?> FindAsync(Guid eventId, CancellationToken ct);

    Task<long> CountAsync(Guid eventId, CancellationToken ct);

    /// <summary>The rejections whose kept body starts with <paramref name="bodyStart"/>.</summary>
    Task<IReadOnlyList<LoggedRejection>> RejectionsAsync(string bodyStart, CancellationToken ct);

    /// <summary>Whether the state of the slot changed, or anything is on its way to change it.</summary>
    Task<bool> TouchedStateAsync(Guid eventId, Guid slotId, CancellationToken ct);
}
