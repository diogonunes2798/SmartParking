namespace Parking.Application.Lifecycle;

/// <summary>A written archive file; the count and hash are of what was serialized, before compression.</summary>
public sealed record ArchiveFile(string FileName, int Count, string Sha256);
