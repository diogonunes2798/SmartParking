using Parking.Application.Common;
using Parking.Domain.Common;
using Parking.Domain.Tariffs;

namespace Parking.Application.Tariffs;

/// <summary>
/// Sets or brings forward the end of a tariff version (decision F2-TAR): the only change a
/// version allows. Sessions keep the version fixed when they opened (B4).
/// </summary>
public sealed class EndTariff(ITariffRepository tariffs, AuditedCommit change, TimeProvider clock)
{
    public async Task<Result<Tariff>> HandleAsync(Guid id, DateTimeOffset validTo, Guid? actorId, CancellationToken cancellationToken)
    {
        if (await tariffs.GetForUpdateAsync(id, cancellationToken) is not { } tariff)
        {
            return Result.Failure<Tariff>(ApplicationErrors.NotFound(nameof(Tariff), id));
        }

        // Nor can a version end in the past (F2-TAR2).
        if (validTo < clock.GetUtcNow())
        {
            return Result.Failure<Tariff>(TariffErrors.InvalidValidity("A tariff version cannot end in the past."));
        }

        var ended = tariff.EndAt(validTo);
        if (!ended.IsSuccess)
        {
            return Result.Failure<Tariff>(ended.Error!);
        }

        return await change.CommitAsync(tariff, "ended", nameof(Tariff), tariff.Id, actorId, [TariffChanged.From(tariff, clock.GetUtcNow())], cancellationToken);
    }
}
