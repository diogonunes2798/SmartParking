namespace Parking.Application.Lifecycle;

/// <summary>What a file holds when read back.</summary>
public sealed record ArchiveContent(int Count, string Sha256, IReadOnlyList<Guid> EventIds);
