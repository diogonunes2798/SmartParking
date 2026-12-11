using Parking.Application.Messaging;
using Parking.Application.Parks;
using Parking.Application.Sensors;
using Parking.Application.Sessions;
using Parking.Application.Slots;
using Parking.Application.Tariffs;
using Parking.Application.Users;

namespace Parking.Infrastructure.Postgres.Persistence.Monolithic;

/// <summary>
/// What each domain event asks of V-PG at commit (Q1). Only a payment asks for anything: the audit entry is
/// already in the transaction, and availability reads the live catalogue (decision 42a).
/// </summary>
internal static class MonolithicEvents
{
    private static readonly HashSet<Type> NothingToApply =
    [
        typeof(ParkChanged), typeof(SensorChanged), typeof(SlotChanged), typeof(TariffChanged),
        typeof(SessionOpened), typeof(SessionExtended), typeof(SessionClosed),
        typeof(UserRegistered), typeof(VehicleAdded), typeof(PaymentMethodAdded), typeof(PersonalDataErased),
    ];

    public static bool Handles(Type type) => type == typeof(SessionPaid) || NothingToApply.Contains(type);
}
