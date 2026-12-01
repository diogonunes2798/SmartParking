using Parking.Application.Common;
using Parking.Domain.Common;

namespace Parking.Application.Persistence;

/// <summary>Translates a failed commit into the stable error codes of spec section 8 (decision F2-CODES).</summary>
public static class CommitErrors
{
    public static DomainError? ToError(this CommitResult result) => result.Status switch
    {
        CommitStatus.Committed => null,
        CommitStatus.StaleVersion => ApplicationErrors.StaleVersion(),
        CommitStatus.UniqueViolation => result.Constraint switch
        {
            ConstraintKeys.SlotCodePerPark => new DomainError("slots.duplicate-code", "Another slot of the park has this code."),
            ConstraintKeys.ActiveSensorPerSlot => new DomainError("sensors.slot-has-active-sensor", "The slot already has an active sensor."),
            ConstraintKeys.TariffPeriodPerZone => new DomainError("tariffs.overlap", "The validity overlaps another tariff version of the zone."),
            ConstraintKeys.OpenSessionPerSlot => new DomainError("sessions.slot-already-occupied", "The slot already has an open session."),
            ConstraintKeys.OpenSessionPerVehicle => new DomainError("sessions.vehicle-already-parked", "The vehicle already has an open session."),
            // A second payment means another request closed or paid the session first (B3).
            ConstraintKeys.PaymentPerSession => ApplicationErrors.StaleVersion(),
            _ => throw new InvalidOperationException($"Unmapped constraint '{result.Constraint}'."),
        },
        _ => throw new InvalidOperationException($"Unknown commit status {result.Status}."),
    };
}
