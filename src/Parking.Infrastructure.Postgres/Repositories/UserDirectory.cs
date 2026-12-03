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

    public async Task<User?> GetUserForUpdateAsync(Guid id, CancellationToken cancellationToken)
    {
        var user = await db.Users.FirstOrDefaultAsync(user => user.Id == id, cancellationToken);
        if (user is not null)
        {
            // The commit writes the row even when no value changes, so two commands on one user
            // conflict on xmin: a vehicle cannot slip past an erasure. One column is enough, and the
            // token keeps this write from restoring a value another command removed.
            db.Entry(user).Property(entity => entity.EncryptedName).IsModified = true;
        }

        return user;
    }

    public async Task<IReadOnlyList<Vehicle>> ListVehiclesForUpdateAsync(Guid userId, CancellationToken cancellationToken) =>
        await db.Vehicles.Where(vehicle => vehicle.UserId == userId).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Guid>> FindVehicleIdsByPlateIndexAsync(string plateIndex, CancellationToken cancellationToken) =>
        await db.Vehicles.Where(vehicle => vehicle.PlateIndex == plateIndex).Select(vehicle => vehicle.Id).ToListAsync(cancellationToken);

    public void AddUser(User user) => db.Users.Add(user);

    public void AddVehicle(Vehicle vehicle) => db.Vehicles.Add(vehicle);

    public void AddPaymentMethod(PaymentMethod paymentMethod) => db.PaymentMethods.Add(paymentMethod);
}
