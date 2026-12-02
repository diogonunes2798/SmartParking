namespace Parking.Application.Lifecycle;

/// <summary>The manifest of one archive batch.</summary>
public sealed record ArchiveBatch(Guid Id, ArchiveBatchState State, ArchiveFile File, DateTimeOffset Boundary);
