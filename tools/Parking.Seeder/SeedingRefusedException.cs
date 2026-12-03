namespace Parking.Seeder;

/// <summary>The environment is not in a state the tool may load into; the message says why.</summary>
internal sealed class SeedingRefusedException(string message) : Exception(message);
