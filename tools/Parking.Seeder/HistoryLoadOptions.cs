namespace Parking.Seeder;

/// <summary>
/// A history of <paramref name="Days"/> days ending at <paramref name="WindowEnd"/> (UTC midnight),
/// each sensor reporting once per <paramref name="ReportInterval"/>, on an existing catalogue.
/// </summary>
internal sealed record HistoryLoadOptions(CatalogueOptions Catalogue, DateTimeOffset WindowEnd, int Days, TimeSpan ReportInterval);
