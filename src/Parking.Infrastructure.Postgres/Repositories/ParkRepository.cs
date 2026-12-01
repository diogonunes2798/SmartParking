using Microsoft.EntityFrameworkCore;
using Parking.Application.Parks;
using Parking.Domain.Parks;
using Parking.Infrastructure.Postgres.Persistence;

namespace Parking.Infrastructure.Postgres.Repositories;

internal sealed class ParkRepository(ParkingDbContext db) : IParkRepository
{
    public Task<Park?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        db.Parks.AsNoTracking().FirstOrDefaultAsync(entity => entity.Id == id, cancellationToken);

    public Task<Park?> GetForUpdateAsync(Guid id, CancellationToken cancellationToken) =>
        db.Parks.FirstOrDefaultAsync(entity => entity.Id == id, cancellationToken);

    public async Task<IReadOnlyList<Park>> ListAsync(CancellationToken cancellationToken) =>
        await db.Parks.AsNoTracking().OrderBy(park => park.Name).ThenBy(park => park.Id).ToListAsync(cancellationToken);

    public void Add(Park entity) => db.Parks.Add(entity);
}
