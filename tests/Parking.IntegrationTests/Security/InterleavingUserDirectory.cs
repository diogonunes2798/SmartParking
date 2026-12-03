using Parking.Application.Users;
using Parking.Domain.Users;

namespace Parking.IntegrationTests.Security;

/// <summary>
/// The real user directory, running another command once, at a chosen point of the one that uses
/// it: after it read the user, or after it listed the vehicles. It makes two concurrent commands
/// interleave the same way every time.
/// </summary>
internal sealed class InterleavingUserDirectory(
    IUserDirectory inner, Func<Task>? afterReadingTheUser = null, Func<Task>? afterListingTheVehicles = null) : IUserDirectory
{
    public async Task<User?> GetUserForUpdateAsync(Guid id, CancellationToken cancellationToken)
    {
        var user = await inner.GetUserForUpdateAsync(id, cancellationToken);
        await RunOnceAsync(ref afterReadingTheUser);
        return user;
    }

    public async Task<IReadOnlyList<Vehicle>> ListVehiclesForUpdateAsync(Guid userId, CancellationToken cancellationToken)
    {
        var vehicles = await inner.ListVehiclesForUpdateAsync(userId, cancellationToken);
        await RunOnceAsync(ref afterListingTheVehicles);
        return vehicles;
    }

    public Task<Vehicle?> GetVehicleAsync(Guid id, CancellationToken cancellationToken) => inner.GetVehicleAsync(id, cancellationToken);

    public Task<PaymentMethod?> GetPaymentMethodAsync(Guid id, CancellationToken cancellationToken) =>
        inner.GetPaymentMethodAsync(id, cancellationToken);

    public Task<IReadOnlyList<Guid>> FindVehicleIdsByPlateIndexAsync(string plateIndex, CancellationToken cancellationToken) =>
        inner.FindVehicleIdsByPlateIndexAsync(plateIndex, cancellationToken);

    public void AddUser(User user) => inner.AddUser(user);

    public void AddVehicle(Vehicle vehicle) => inner.AddVehicle(vehicle);

    public void AddPaymentMethod(PaymentMethod paymentMethod) => inner.AddPaymentMethod(paymentMethod);

    private static Task RunOnceAsync(ref Func<Task>? action)
    {
        var pending = action;
        action = null;
        return pending?.Invoke() ?? Task.CompletedTask;
    }
}
