namespace Parking.Simulator.Expected;

/// <summary>A paid session.</summary>
internal sealed record ExpectedSession(Guid SlotId, ExpectedTariff Tariff, DateTimeOffset StartedAt, DateTimeOffset EndedAt, DateTimeOffset PaidAt);
