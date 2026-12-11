namespace Parking.IntegrationTests.Security;

public sealed record ErasableDriver(Guid UserId, Guid VehicleId, Guid PaymentMethodId, HttpClient Client);
