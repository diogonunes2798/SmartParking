namespace Parking.Simulator.Profiles;

/// <summary>Profiles for <paramref name="Zones"/> zones over <paramref name="Days"/> days from <paramref name="Start"/>.</summary>
internal sealed record ProfileOptions(int Seed, DateTimeOffset Start, int Days, int Zones);
