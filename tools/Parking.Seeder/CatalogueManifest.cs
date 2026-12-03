namespace Parking.Seeder;

/// <summary>
/// The ids a catalogue got, in the order of the slot codes, so the history and the load generator
/// can name them by position. Identifiers only: no names, e-mails or plates.
/// </summary>
internal sealed record CatalogueManifest(
    int Seed,
    DateTimeOffset CreatedAt,
    Guid OperatorId,
    int Zones,
    IReadOnlyList<CatalogueSlot> Slots,
    IReadOnlyList<CatalogueDriver> Drivers,
    IReadOnlyList<CatalogueSession> OpenSessions);
