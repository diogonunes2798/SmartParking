using Microsoft.EntityFrameworkCore;
using Parking.Application.Sensors;
using Parking.Domain.Sensors;
using Parking.Infrastructure.Postgres.Persistence;

namespace Parking.Infrastructure.Postgres.Repositories;

internal sealed class SensorRepository(ParkingDbContext db) : ISensorRepository
{
    public Task<Sensor?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        db.Sensors.AsNoTracking().FirstOrDefaultAsync(entity => entity.Id == id, cancellationToken);

    // Tracked on purpose: the commit checks the xmin concurrency token.
    public Task<Sensor?> GetForUpdateAsync(Guid id, CancellationToken cancellationToken) =>
        db.Sensors.FirstOrDefaultAsync(entity => entity.Id == id, cancellationToken); // cwm:ignore AP010

    // Uses ix_sensors_slot_id; version 7 ids order by creation.
    public async Task<IReadOnlyList<Sensor>> ListBySlotAsync(Guid slotId, CancellationToken cancellationToken) =>
        await db.Sensors.AsNoTracking().Where(sensor => sensor.SlotId == slotId).OrderBy(sensor => sensor.Id).ToListAsync(cancellationToken);

    public void Add(Sensor entity) => db.Sensors.Add(entity);
}
