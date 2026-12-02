namespace Parking.Application.Lifecycle;

/// <summary>The manifests of the archive batches.</summary>
public interface IArchiveCatalog
{
    Task AddAsync(ArchiveBatch batch, CancellationToken cancellationToken);

    Task SetStateAsync(Guid batchId, ArchiveBatchState state, CancellationToken cancellationToken);

    /// <summary>Batches exported or verified but not yet marked, oldest first.</summary>
    Task<IReadOnlyList<ArchiveBatch>> ListUnfinishedAsync(CancellationToken cancellationToken);
}
