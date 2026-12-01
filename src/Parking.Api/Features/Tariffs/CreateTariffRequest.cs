using Parking.Application.Tariffs;

namespace Parking.Api.Features.Tariffs;

/// <summary>Body of POST /tariffs. Instants in UTC; validity is [validFrom, validTo), open-ended when validTo is null.</summary>
internal sealed record CreateTariffRequest(
    Guid ZoneId,
    DateTimeOffset ValidFrom,
    DateTimeOffset? ValidTo,
    decimal PricePerHour,
    decimal MinimumPerPeriod,
    decimal MaximumPerPeriod)
{
    public TariffData ToData() => new(ZoneId, ValidFrom, ValidTo, PricePerHour, MinimumPerPeriod, MaximumPerPeriod);
}
