using Parking.Domain.Users;

namespace Parking.Application.Users;

/// <summary>
/// Users, vehicles and payment methods. There are no endpoints to create them; tests and
/// the simulator seed them through this interface (decisions F2-USR, F4-SEC).
/// </summary>
public interface IUserDirectory
{
    Task<Vehicle?> GetVehicleAsync(Guid id, CancellationToken cancellationToken);

    Task<PaymentMethod?> GetPaymentMethodAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// The user, tracked. The commit writes the user, changed or not, and answers stale-version when
    /// another command committed one for the same user meanwhile, in every variant.
    /// </summary>
    Task<User?> GetUserForUpdateAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>The user's vehicles, tracked.</summary>
    Task<IReadOnlyList<Vehicle>> ListVehiclesForUpdateAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>The vehicles with this plate index (Q16); uses the index on it.</summary>
    Task<IReadOnlyList<Guid>> FindVehicleIdsByPlateIndexAsync(string plateIndex, CancellationToken cancellationToken);

    void AddUser(User user);

    void AddVehicle(Vehicle vehicle);

    void AddPaymentMethod(PaymentMethod paymentMethod);
}
