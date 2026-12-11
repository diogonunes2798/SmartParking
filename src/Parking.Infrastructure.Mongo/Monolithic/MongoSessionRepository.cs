using Parking.Application.Sessions;
using Parking.Domain.Sessions;

namespace Parking.Infrastructure.Mongo.Monolithic;

internal sealed class MongoSessionRepository(MongoCommandContext context) : ISessionRepository
{
    public async Task<ParkingSession?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        (await context.ReadAsync<ParkingSession>(MonolithicCollections.Sessions, MongoFilters.By("_id", id), cancellationToken)).SingleOrDefault();

    public async Task<ParkingSession?> GetForUpdateAsync(Guid id, CancellationToken cancellationToken) =>
        (await context.TrackAsync<ParkingSession>(MonolithicCollections.Sessions, MongoFilters.By("_id", id), cancellationToken)).SingleOrDefault();

    public void Add(ParkingSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        context.Add(MonolithicCollections.Sessions, session.Id, session);
    }

    public void AddPayment(Payment payment)
    {
        ArgumentNullException.ThrowIfNull(payment);
        context.Add(MonolithicCollections.Payments, payment.Id, payment);
    }
}
