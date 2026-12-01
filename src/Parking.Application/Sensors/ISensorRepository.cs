using Parking.Domain.Sensors;

namespace Parking.Application.Sensors;

public interface ISensorRepository
{
    Task<Sensor?> GetAsync(Guid id, CancellationToken cancellationToken);

    Task<Sensor?> GetForUpdateAsync(Guid id, CancellationToken cancellationToken);

    void Add(Sensor sensor);
}
