using Microsoft.EntityFrameworkCore;
using Parking.Application.Slots;
using Parking.Domain.Slots;
using Parking.Infrastructure.Postgres.Persistence;

namespace Parking.Infrastructure.Postgres.Repositories;

internal sealed class SlotRepository(ParkingDbContext db) : ISlotRepository
{
    public Task<ParkingSlot?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        db.Slots.AsNoTracking().FirstOrDefaultAsync(entity => entity.Id == id, cancellationToken);

    // Tracked on purpose: the commit checks the xmin concurrency token.
    public Task<ParkingSlot?> GetForUpdateAsync(Guid id, CancellationToken cancellationToken) =>
        db.Slots.FirstOrDefaultAsync(entity => entity.Id == id, cancellationToken); // cwm:ignore AP010

    // Uses uq_slots_park_code (park_id, code).
    public async Task<IReadOnlyList<ParkingSlot>> ListByParkAsync(Guid parkId, CancellationToken cancellationToken) =>
        await db.Slots.AsNoTracking().Where(slot => slot.ParkId == parkId).OrderBy(slot => slot.Code).ToListAsync(cancellationToken);

    public void Add(ParkingSlot entity) => db.Slots.Add(entity);
}
