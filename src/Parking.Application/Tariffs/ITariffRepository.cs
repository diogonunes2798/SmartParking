using Parking.Domain.Tariffs;

namespace Parking.Application.Tariffs;

public interface ITariffRepository
{
    Task<Tariff?> GetAsync(Guid id, CancellationToken cancellationToken);

    Task<Tariff?> GetForUpdateAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>The tariff version of the zone valid at <paramref name="instant"/>, if any.</summary>
    Task<Tariff?> FindValidAtAsync(Guid zoneId, DateTimeOffset instant, CancellationToken cancellationToken);

    /// <summary>The versions of a zone, without tracking, by start of validity.</summary>
    Task<IReadOnlyList<Tariff>> ListByZoneAsync(Guid zoneId, CancellationToken cancellationToken);

    void Add(Tariff tariff);
}
