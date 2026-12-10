namespace Parking.Infrastructure.Redis;

/// <summary>Keys of the registrations of <see cref="RedisConnection"/> besides the main one.</summary>
internal static class RedisConnectionKeys
{
    /// <summary>
    /// The connection of the availability and nearby reads (F5-E3-READS): the main one, unless
    /// <see cref="RedisServiceCollectionExtensions.AddRedisInfrastructure"/> was asked for a separate one.
    /// </summary>
    public const string Reads = "redis-reads";
}
