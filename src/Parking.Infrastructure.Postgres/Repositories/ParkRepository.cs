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

    public void Add(Park entity) => db.Parks.Add(entity);
}
