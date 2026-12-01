using Microsoft.EntityFrameworkCore;
using Parking.Application.Sensors;
using Parking.Domain.Sensors;
using Parking.Infrastructure.Postgres.Persistence;

namespace Parking.Infrastructure.Postgres.Repositories;

internal sealed class SensorRepository(ParkingDbContext db) : ISensorRepository
{
    public Task<Sensor?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        db.Sensors.AsNoTracking().FirstOrDefaultAsync(entity => entity.Id == id, cancellationToken);

    public Task<Sensor?> GetForUpdateAsync(Guid id, CancellationToken cancellationToken) =>
        db.Sensors.FirstOrDefaultAsync(entity => entity.Id == id, cancellationToken);

    public void Add(Sensor entity) => db.Sensors.Add(entity);
}
