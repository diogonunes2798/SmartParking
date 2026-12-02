namespace Parking.Application.Lifecycle;

/// <summary>The cold storage (Q4): compressed files, each written once and never replaced.</summary>
public interface IEventArchive
{
    /// <summary>Writes the events to a new file and returns only once it is on disk.</summary>
    Task<ArchiveFile> WriteAsync(IReadOnlyList<ArchivableEvent> events, CancellationToken cancellationToken);

    /// <summary>Reads a file back; null when it is missing or cannot be read.</summary>
    Task<ArchiveContent?> ReadAsync(string fileName, CancellationToken cancellationToken);
}
