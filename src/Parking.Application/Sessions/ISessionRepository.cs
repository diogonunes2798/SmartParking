using Parking.Domain.Sessions;

namespace Parking.Application.Sessions;

public interface ISessionRepository
{
    /// <summary>Reads a session without tracking; changes to it are never saved.</summary>
    Task<ParkingSession?> GetAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Loads a session to change it; the commit checks its concurrency token.</summary>
    Task<ParkingSession?> GetForUpdateAsync(Guid id, CancellationToken cancellationToken);

    void Add(ParkingSession session);

    void AddPayment(Payment payment);
}
