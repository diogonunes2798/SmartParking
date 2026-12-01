using Parking.Domain.Sensors;

namespace Parking.Application.Sensors;

public interface ISensorRepository
{
    Task<Sensor?> GetAsync(Guid id, CancellationToken cancellationToken);

    Task<Sensor?> GetForUpdateAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>The sensors of a slot (active and inactive), without tracking, oldest first.</summary>
    Task<IReadOnlyList<Sensor>> ListBySlotAsync(Guid slotId, CancellationToken cancellationToken);

    void Add(Sensor sensor);
}
