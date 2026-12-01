using Microsoft.EntityFrameworkCore;
using Parking.Application.Tariffs;
using Parking.Domain.Tariffs;
using Parking.Infrastructure.Postgres.Persistence;

namespace Parking.Infrastructure.Postgres.Repositories;

internal sealed class TariffRepository(ParkingDbContext db) : ITariffRepository
{
    public Task<Tariff?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        db.Tariffs.AsNoTracking().FirstOrDefaultAsync(tariff => tariff.Id == id, cancellationToken);

    // Tracked on purpose: the commit checks the xmin concurrency token.
    public Task<Tariff?> GetForUpdateAsync(Guid id, CancellationToken cancellationToken) =>
        db.Tariffs.FirstOrDefaultAsync(tariff => tariff.Id == id, cancellationToken); // cwm:ignore AP010

    // Same half-open period as Tariff.IsValidAt and the exclusion constraint's tstzrange.
    // The constraint guarantees at most one match.
    public Task<Tariff?> FindValidAtAsync(Guid zoneId, DateTimeOffset instant, CancellationToken cancellationToken) =>
        db.Tariffs.AsNoTracking()
            .Where(tariff => tariff.ZoneId == zoneId
                && tariff.ValidFrom <= instant
                && (tariff.ValidTo == null || instant < tariff.ValidTo))
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<Tariff>> ListByZoneAsync(Guid zoneId, CancellationToken cancellationToken) =>
        await db.Tariffs.AsNoTracking().Where(tariff => tariff.ZoneId == zoneId).OrderBy(tariff => tariff.ValidFrom).ToListAsync(cancellationToken);

    public void Add(Tariff tariff) => db.Tariffs.Add(tariff);
}
