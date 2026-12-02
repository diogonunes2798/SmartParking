namespace Parking.Simulator.Sending;

/// <summary>What a seeding did; <see cref="Failures"/> holds the first twenty, described.</summary>
internal sealed record SeedResult(int Slots, int Sent, int Accepted, int Duplicates, int Failed, double Seconds, IReadOnlyList<string> Failures);
