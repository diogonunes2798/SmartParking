using Parking.Domain.Slots;

namespace Parking.Application.Slots;

public interface ISlotRepository
{
    Task<ParkingSlot?> GetAsync(Guid id, CancellationToken cancellationToken);

    Task<ParkingSlot?> GetForUpdateAsync(Guid id, CancellationToken cancellationToken);

    void Add(ParkingSlot slot);
}
