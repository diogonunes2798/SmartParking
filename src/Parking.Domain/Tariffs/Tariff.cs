using Parking.Domain.Common;

namespace Parking.Domain.Tariffs;

/// <summary>
/// An immutable tariff version of a zone, valid in [<see cref="ValidFrom"/>, <see cref="ValidTo"/>).
/// Only <see cref="ValidTo"/> may be set or shortened (decision F2-TAR); overlaps within a
/// zone are rejected by the database.
/// </summary>
public sealed class Tariff
{
    private Tariff()
    {
    }

    public Guid Id { get; private set; }

    public Guid ZoneId { get; private set; }

    public DateTimeOffset ValidFrom { get; private set; }

    public DateTimeOffset? ValidTo { get; private set; }

    public decimal PricePerHour { get; private set; }

    public decimal MinimumPerPeriod { get; private set; }

    public decimal MaximumPerPeriod { get; private set; }

    public long Version { get; private set; }

    public static Tariff Create(
        Guid zoneId,
        DateTimeOffset validFrom,
        DateTimeOffset? validTo,
        decimal pricePerHour,
        decimal minimumPerPeriod,
        decimal maximumPerPeriod)
    {
        Instants.RequireUtc(validFrom, nameof(validFrom));
        if (validTo is { } end)
        {
            Instants.RequireUtc(end, nameof(validTo));
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(end, validFrom, nameof(validTo));
        }

        ArgumentOutOfRangeException.ThrowIfNegative(pricePerHour);
        ArgumentOutOfRangeException.ThrowIfNegative(minimumPerPeriod);
        ArgumentOutOfRangeException.ThrowIfLessThan(maximumPerPeriod, minimumPerPeriod);

        return new Tariff
        {
            Id = Guid.CreateVersion7(),
            ZoneId = zoneId,
            ValidFrom = validFrom,
            ValidTo = validTo,
            PricePerHour = pricePerHour,
            MinimumPerPeriod = minimumPerPeriod,
            MaximumPerPeriod = maximumPerPeriod,
            Version = 1,
        };
    }

    public bool IsValidAt(DateTimeOffset instant) =>
        instant >= ValidFrom && (ValidTo is null || instant < ValidTo);

    public Result EndAt(DateTimeOffset validTo)
    {
        Instants.RequireUtc(validTo, nameof(validTo));

        if (validTo <= ValidFrom)
        {
            return Result.Failure(TariffErrors.InvalidValidity("The end of validity must be after its start."));
        }

        if (ValidTo is { } current && validTo > current)
        {
            return Result.Failure(TariffErrors.InvalidValidity("The end of validity can only be set or brought forward."));
        }

        ValidTo = validTo;
        Version++;
        return Result.Success();
    }
}
