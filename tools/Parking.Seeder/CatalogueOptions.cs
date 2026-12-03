namespace Parking.Seeder;

/// <summary>
/// Size of the catalogue. The defaults are those of F5-6A (10 zones x 5 parks x 100 slots), with
/// enough drivers and initially open sessions for the peak of E3 (F5-7B).
/// </summary>
internal sealed record CatalogueOptions(
    int Seed, int Zones = 10, int ParksPerZone = 5, int SlotsPerPark = 100, int Drivers = 5000, int OpenSessions = 2000)
{
    public int Slots => Zones * ParksPerZone * SlotsPerPark;
}
