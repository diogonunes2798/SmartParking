namespace Parking.Application.Lifecycle;

/// <summary>A stored event and its full, type-preserving text form, one line of the archive.</summary>
public sealed record ArchivableEvent(Guid EventId, string Document);
