using MongoDB.Bson;
using Parking.Application.Users;
using Parking.Domain.Users;

namespace Parking.Infrastructure.Mongo.Monolithic;

internal sealed class MongoUserDirectory(MongoCommandContext context) : IUserDirectory
{
    public async Task<Vehicle?> GetVehicleAsync(Guid id, CancellationToken cancellationToken) =>
        (await context.ReadAsync<Vehicle>(MonolithicCollections.Vehicles, MongoFilters.By("_id", id), cancellationToken)).SingleOrDefault();

    public async Task<PaymentMethod?> GetPaymentMethodAsync(Guid id, CancellationToken cancellationToken) =>
        (await context.ReadAsync<PaymentMethod>(MonolithicCollections.PaymentMethods, MongoFilters.By("_id", id), cancellationToken)).SingleOrDefault();

    // Touched: the commit writes the user even when nothing changed, so two commands on one user conflict
    // and a vehicle cannot slip past an erasure.
    public async Task<User?> GetUserForUpdateAsync(Guid id, CancellationToken cancellationToken) =>
        (await context.TrackAsync<User>(MonolithicCollections.Users, MongoFilters.By("_id", id), cancellationToken, touch: true)).SingleOrDefault();

    // Uses ix_vehicles_user.
    public async Task<IReadOnlyList<Vehicle>> ListVehiclesForUpdateAsync(Guid userId, CancellationToken cancellationToken) =>
        await context.TrackAsync<Vehicle>(MonolithicCollections.Vehicles, MongoFilters.By("userId", userId), cancellationToken);

    // Uses ix_vehicles_plate_index.
    public async Task<IReadOnlyList<Guid>> FindVehicleIdsByPlateIndexAsync(string plateIndex, CancellationToken cancellationToken)
    {
        var vehicles = await context.ReadAsync<Vehicle>(
            MonolithicCollections.Vehicles, new BsonDocument("plateIndex", plateIndex), cancellationToken);
        return [.. vehicles.Select(vehicle => vehicle.Id)];
    }

    public void AddUser(User user)
    {
        ArgumentNullException.ThrowIfNull(user);
        context.Add(MonolithicCollections.Users, user.Id, user);
    }

    public void AddVehicle(Vehicle vehicle)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        context.Add(MonolithicCollections.Vehicles, vehicle.Id, vehicle);
    }

    public void AddPaymentMethod(PaymentMethod paymentMethod)
    {
        ArgumentNullException.ThrowIfNull(paymentMethod);
        context.Add(MonolithicCollections.PaymentMethods, paymentMethod.Id, paymentMethod);
    }
}
