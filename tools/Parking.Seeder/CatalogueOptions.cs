namespace Parking.Seeder;

/// <summary>The shape of the catalogue (F5-6A(6), F5-H(4)). The reference one is 10 zones of 5 parks of 100 slots.</summary>
internal sealed record CatalogueOptions(int Seed, int Zones, int ParksPerZone, int SlotsPerPark, int Drivers, int OpenSessions)
{
    public int Slots => Zones * ParksPerZone * SlotsPerPark;
}
