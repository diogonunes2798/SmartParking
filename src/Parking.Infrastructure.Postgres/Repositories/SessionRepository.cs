using Microsoft.EntityFrameworkCore;
using Parking.Application.Sessions;
using Parking.Domain.Sessions;
using Parking.Infrastructure.Postgres.Persistence;

namespace Parking.Infrastructure.Postgres.Repositories;

internal sealed class SessionRepository(ParkingDbContext db) : ISessionRepository
{
    public Task<ParkingSession?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        db.Sessions.AsNoTracking().FirstOrDefaultAsync(session => session.Id == id, cancellationToken);

    public Task<ParkingSession?> GetForUpdateAsync(Guid id, CancellationToken cancellationToken) =>
        db.Sessions.FirstOrDefaultAsync(session => session.Id == id, cancellationToken);

    public void Add(ParkingSession session) => db.Sessions.Add(session);

    public void AddPayment(Payment payment) => db.Payments.Add(payment);
}
