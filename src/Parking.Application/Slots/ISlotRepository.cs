using Parking.Domain.Slots;

namespace Parking.Application.Slots;

public interface ISlotRepository
{
    Task<ParkingSlot?> GetAsync(Guid id, CancellationToken cancellationToken);

    Task<ParkingSlot?> GetForUpdateAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>The slots of a park, without tracking, ordered by code.</summary>
    Task<IReadOnlyList<ParkingSlot>> ListByParkAsync(Guid parkId, CancellationToken cancellationToken);

    void Add(ParkingSlot slot);
}
