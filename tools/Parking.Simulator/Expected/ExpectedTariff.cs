namespace Parking.Simulator.Expected;

/// <summary>The prices fixed when a session opens (spec section 9).</summary>
internal sealed record ExpectedTariff(decimal PricePerHour, decimal Minimum, decimal Maximum);
