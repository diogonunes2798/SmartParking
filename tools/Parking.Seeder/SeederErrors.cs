namespace Parking.Seeder;

/// <summary>Why the tool refuses to write. A refused build starts again from empty volumes.</summary>
internal static class SeederErrors
{
    public const string CatalogueNotEmpty = "seeding.catalogue-not-empty";
    public const string CatalogueMismatch = "seeding.catalogue-mismatch";
    public const string EventsNotEmpty = "seeding.events-not-empty";
    public const string ClockNotAtWindowEnd = "seeding.clock-not-at-window-end";
    public const string WindowNotAtMidnight = "seeding.window-not-at-midnight";
}
