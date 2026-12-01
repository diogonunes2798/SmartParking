using Parking.Application.Messaging;
using Parking.Domain.Tariffs;

namespace Parking.Application.Tariffs;

/// <summary>The full state of a tariff version after a change (decision F2-EVENTS).</summary>
public sealed record TariffChanged(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid TariffId,
    Guid ZoneId,
    DateTimeOffset ValidFrom,
    DateTimeOffset? ValidTo,
    decimal PricePerHour,
    decimal MinimumPerPeriod,
    decimal MaximumPerPeriod,
    long Version) : OutboxEvent(EventId, OccurredAt)
{
    public override string Type => "tariffs.changed";

    public static TariffChanged From(Tariff tariff, DateTimeOffset occurredAt) => new(
        Guid.CreateVersion7(), occurredAt, tariff.Id, tariff.ZoneId, tariff.ValidFrom, tariff.ValidTo,
        tariff.PricePerHour, tariff.MinimumPerPeriod, tariff.MaximumPerPeriod, tariff.Version);
}
