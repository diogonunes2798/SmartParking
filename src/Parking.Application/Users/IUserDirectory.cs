using Parking.Domain.Users;

namespace Parking.Application.Users;

/// <summary>
/// Users, vehicles and payment methods. There are no endpoints to create them; tests and
/// the simulator seed them through this interface (decision F2-USR).
/// </summary>
public interface IUserDirectory
{
    Task<Vehicle?> GetVehicleAsync(Guid id, CancellationToken cancellationToken);

    Task<PaymentMethod?> GetPaymentMethodAsync(Guid id, CancellationToken cancellationToken);

    void AddUser(User user);

    void AddVehicle(Vehicle vehicle);

    void AddPaymentMethod(PaymentMethod paymentMethod);
}
