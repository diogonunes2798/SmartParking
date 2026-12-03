using Parking.Simulator.Generation;

namespace Parking.Simulator.Profiles;

/// <summary>A slot, its sensor and the zone whose profile it follows.</summary>
internal sealed record ProfiledSlot(SimulatedSlot Slot, int Zone);
