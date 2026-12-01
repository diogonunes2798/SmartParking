namespace Parking.Infrastructure.Postgres.Persistence;

/// <summary>
/// Database constraint names that the unit of work translates into application outcomes
/// (and from there into stable error codes).
/// </summary>
internal static class ConstraintNames
{
    public const string SlotParkCode = "uq_slots_park_code";
    public const string SensorActiveSlot = "uq_sensors_active_slot";
    public const string TariffZonePeriod = "ex_tariffs_zone_period";
    public const string SessionOpenSlot = "uq_sessions_open_slot";
    public const string SessionOpenVehicle = "uq_sessions_open_vehicle";
    public const string PaymentSession = "uq_payments_session";
}
