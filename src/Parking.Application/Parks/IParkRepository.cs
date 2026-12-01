using Parking.Domain.Parks;

namespace Parking.Application.Parks;

public interface IParkRepository
{
    Task<Park?> GetAsync(Guid id, CancellationToken cancellationToken);

    Task<Park?> GetForUpdateAsync(Guid id, CancellationToken cancellationToken);

    void Add(Park park);
}
