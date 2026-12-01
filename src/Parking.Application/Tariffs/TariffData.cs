namespace Parking.Application.Tariffs;

public sealed record TariffData(
    Guid ZoneId,
    DateTimeOffset ValidFrom,
    DateTimeOffset? ValidTo,
    decimal PricePerHour,
    decimal MinimumPerPeriod,
    decimal MaximumPerPeriod);
