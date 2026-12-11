using Parking.Application.Parks;
using Parking.Application.Sensors;
using Parking.Application.Sessions;
using Parking.Application.Slots;
using Parking.Application.Tariffs;
using Parking.Application.Users;

namespace Parking.Application.Messaging;

/// <summary>
/// What each domain event asks of a variant without a bus at commit (Q1), the same for V-PG and V-MG. Only a
/// payment asks for anything: the audit entry is already in the transaction, and availability reads the live
/// catalogue (decision 42a). A new event has to be listed here before either variant accepts it.
/// </summary>
public static class MonolithicEvents
{
    private static readonly HashSet<Type> NothingToApply =
    [
        typeof(ParkChanged), typeof(SensorChanged), typeof(SlotChanged), typeof(TariffChanged),
        typeof(SessionOpened), typeof(SessionExtended), typeof(SessionClosed),
        typeof(UserRegistered), typeof(VehicleAdded), typeof(PaymentMethodAdded), typeof(PersonalDataErased),
    ];

    public static bool Handles(Type type) => type == typeof(SessionPaid) || NothingToApply.Contains(type);
}
