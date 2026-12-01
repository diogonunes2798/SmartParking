using Parking.Application.Common;
using Parking.Domain.Common;
using Parking.Domain.Tariffs;

namespace Parking.Application.Tariffs;

/// <summary>Creates a tariff version; an overlap within the zone answers tariffs.overlap.</summary>
public sealed class CreateTariff(ITariffRepository tariffs, AuditedCommit change, TimeProvider clock)
{
    public Task<Result<Tariff>> HandleAsync(TariffData data, Guid? actorId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(data);

        // The tariff history cannot be rewritten: a version cannot start in the past (F2-TAR2).
        if (data.ValidFrom < clock.GetUtcNow())
        {
            return Task.FromResult(Result.Failure<Tariff>(TariffErrors.InvalidValidity("A tariff version cannot start in the past.")));
        }

        var tariff = Tariff.Create(data.ZoneId, data.ValidFrom, data.ValidTo, data.PricePerHour, data.MinimumPerPeriod, data.MaximumPerPeriod);
        tariffs.Add(tariff);

        return change.CommitAsync(tariff, "created", nameof(Tariff), tariff.Id, actorId, [TariffChanged.From(tariff, clock.GetUtcNow())], cancellationToken);
    }
}
