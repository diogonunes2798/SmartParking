namespace Parking.Infrastructure.Mongo.Monolithic;

/// <summary>The collections of V-MG besides the event log, which H also has.</summary>
internal static class MonolithicCollections
{
    public const string Parks = "parks";
    public const string Slots = "slots";
    public const string Sensors = "sensors";
    public const string Tariffs = "tariffs";

    /// <summary>One document per zone, written by every command that changes a tariff of it.</summary>
    public const string TariffGuards = "tariff_guards";

    public const string Sessions = "sessions";
    public const string Payments = "payments";
    public const string Users = "users";
    public const string Vehicles = "vehicles";
    public const string PaymentMethods = "payment_methods";
    public const string AuditEntries = "audit_entries";

    /// <summary>The latest state of each slot, written with its event.</summary>
    public const string SlotState = "slot_state";

    public const string AggregationState = "aggregation_state";
    public const string ArchiveBatches = "archive_batches";

    public static string Occupancy(string level) => $"occupancy_{level}";

    public static string Revenue(string level) => $"revenue_{level}";
}
