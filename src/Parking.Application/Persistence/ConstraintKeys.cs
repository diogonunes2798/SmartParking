namespace Parking.Application.Persistence;

/// <summary>
/// Uniqueness rules the use cases translate into error codes. Each implementation maps its
/// own constraint names to these keys.
/// </summary>
public static class ConstraintKeys
{
    public const string SlotCodePerPark = "slot-code-per-park";
    public const string ActiveSensorPerSlot = "active-sensor-per-slot";
    public const string TariffPeriodPerZone = "tariff-period-per-zone";
    public const string OpenSessionPerSlot = "open-session-per-slot";
    public const string OpenSessionPerVehicle = "open-session-per-vehicle";
    public const string PaymentPerSession = "payment-per-session";
}
