namespace Parking.Api.Security;

/// <summary>
/// The roles of spec section 8. Each role is also the name of the authorization
/// policy that requires it. There is no hierarchy: Admin does not imply any other role.
/// </summary>
internal static class Roles
{
    public const string Sensor = nameof(Sensor);
    public const string Driver = nameof(Driver);
    public const string ParkOperator = nameof(ParkOperator);
    public const string MunicipalManager = nameof(MunicipalManager);
    public const string Admin = nameof(Admin);

    public static IReadOnlyList<string> All { get; } = [Sensor, Driver, ParkOperator, MunicipalManager, Admin];
}
