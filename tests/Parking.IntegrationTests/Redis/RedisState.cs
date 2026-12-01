using StackExchange.Redis;

namespace Parking.IntegrationTests.Redis;

/// <summary>Reads of the occupancy keys of spec section 6.3, for assertions.</summary>
internal static class RedisState
{
    public static async Task<Dictionary<string, string>> SlotAsync(IDatabase db, Guid slotId) =>
        (await db.HashGetAllAsync($"slot:{slotId}")).ToDictionary(e => e.Name.ToString(), e => e.Value.ToString(), StringComparer.Ordinal);

    /// <summary>Free slots of a vehicle type in <c>free:{scope}:{id}</c>; a missing field is 0.</summary>
    public static async Task<long> FreeAsync(IDatabase db, string scope, Guid id, string vehicleType)
    {
        var value = await db.HashGetAsync($"free:{scope}:{id}", vehicleType);
        return value.IsNull ? 0 : (long)value;
    }
}
