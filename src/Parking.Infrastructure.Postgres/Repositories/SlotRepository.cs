using Microsoft.EntityFrameworkCore;
using Parking.Application.Slots;
using Parking.Domain.Slots;
using Parking.Infrastructure.Postgres.Persistence;

namespace Parking.Infrastructure.Postgres.Repositories;

internal sealed class SlotRepository(ParkingDbContext db) : ISlotRepository
{
    public Task<ParkingSlot?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        db.Slots.AsNoTracking().FirstOrDefaultAsync(entity => entity.Id == id, cancellationToken);

    public Task<ParkingSlot?> GetForUpdateAsync(Guid id, CancellationToken cancellationToken) =>
        db.Slots.FirstOrDefaultAsync(entity => entity.Id == id, cancellationToken);

    public void Add(ParkingSlot entity) => db.Slots.Add(entity);
}
