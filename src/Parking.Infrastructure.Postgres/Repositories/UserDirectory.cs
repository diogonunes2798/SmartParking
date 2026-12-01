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

    public void AddUser(User user) => db.Users.Add(user);

    public void AddVehicle(Vehicle vehicle) => db.Vehicles.Add(vehicle);

    public void AddPaymentMethod(PaymentMethod paymentMethod) => db.PaymentMethods.Add(paymentMethod);
}
