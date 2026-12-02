namespace Parking.Simulator.Sending;

/// <summary>The load's events; <see cref="NewTypeAccepted"/> counts those of the new sensor type.</summary>
internal sealed record LoadSummary(int Sent, int Accepted, int Failed, int NewTypeAccepted, double AchievedPerSecond);
