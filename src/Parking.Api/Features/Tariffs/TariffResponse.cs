using Parking.Domain.Tariffs;

namespace Parking.Api.Features.Tariffs;

internal sealed record TariffResponse(
    Guid Id,
    Guid ZoneId,
    DateTimeOffset ValidFrom,
    DateTimeOffset? ValidTo,
    decimal PricePerHour,
    decimal MinimumPerPeriod,
    decimal MaximumPerPeriod,
    long Version)
{
    public static TariffResponse From(Tariff tariff) => new(
        tariff.Id, tariff.ZoneId, tariff.ValidFrom, tariff.ValidTo, tariff.PricePerHour,
        tariff.MinimumPerPeriod, tariff.MaximumPerPeriod, tariff.Version);
}
