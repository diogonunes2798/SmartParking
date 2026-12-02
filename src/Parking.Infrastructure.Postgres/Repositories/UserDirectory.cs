using Microsoft.EntityFrameworkCore;
using Parking.Application.Users;
using Parking.Domain.Users;
using Parking.Infrastructure.Postgres.Persistence;

namespace Parking.Infrastructure.Postgres.Repositories;

internal sealed class UserDirectory(ParkingDbContext db) : IUserDirectory
{
    public Task<Vehicle?> GetVehicleAsync(Guid id, CancellationToken cancellationToken) =>
        db.Vehicles.AsNoTracking().FirstOrDefaultAsync(vehicle => vehicle.Id == id, cancellationToken);

    public Task<PaymentMethod?> GetPaymentMethodAsync(Guid id, CancellationToken cancellationToken) =>
        db.PaymentMethods.AsNoTracking().FirstOrDefaultAsync(method => method.Id == id, cancellationToken);

    public Task<User?> GetUserForUpdateAsync(Guid id, CancellationToken cancellationToken) =>
        db.Users.FirstOrDefaultAsync(user => user.Id == id, cancellationToken);

    public async Task<IReadOnlyList<Vehicle>> ListVehiclesForUpdateAsync(Guid userId, CancellationToken cancellationToken) =>
        await db.Vehicles.Where(vehicle => vehicle.UserId == userId).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Guid>> FindVehicleIdsByPlateIndexAsync(string plateIndex, CancellationToken cancellationToken) =>
        await db.Vehicles.Where(vehicle => vehicle.PlateIndex == plateIndex).Select(vehicle => vehicle.Id).ToListAsync(cancellationToken);

    public void AddUser(User user) => db.Users.Add(user);

    public void AddVehicle(Vehicle vehicle) => db.Vehicles.Add(vehicle);

    public void AddPaymentMethod(PaymentMethod paymentMethod) => db.PaymentMethods.Add(paymentMethod);
}
