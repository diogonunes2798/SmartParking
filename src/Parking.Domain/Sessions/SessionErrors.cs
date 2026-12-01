using Parking.Domain.Common;

namespace Parking.Domain.Sessions;

/// <summary>Stable business codes of the sessions module (spec section 8; decision F2-CODES).</summary>
public static class SessionErrors
{
    public const string InvalidStateCode = "sessions.invalid-state";
    public const string InvalidExtensionCode = "sessions.invalid-extension";
    public const string NoTariffCode = "sessions.no-tariff";
    public const string SlotInactiveCode = "sessions.slot-inactive";

    public static DomainError InvalidState(SessionStatus status, string operation) =>
        new(InvalidStateCode, $"A session in state {status} cannot be {operation}.");

    public static DomainError InvalidExtension(string detail) => new(InvalidExtensionCode, detail);

    public static DomainError NoTariff() =>
        new(NoTariffCode, "No tariff of the slot's zone is valid when the session starts.");

    public static DomainError SlotInactive() =>
        new(SlotInactiveCode, "The slot is inactive; sessions cannot open on it (decision F2-SLOT).");

    public static DomainError InvalidPlannedEnd() =>
        new(ErrorCodes.ValidationFailed, "The planned end must be after the start of the session.");
}
