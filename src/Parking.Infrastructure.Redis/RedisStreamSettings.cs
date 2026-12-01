namespace Parking.Infrastructure.Redis;

/// <summary>
/// Configuration section <c>Redis:Streams</c>. <see cref="DomainStreamMaxLength"/> is the
/// approximate MAXLEN of stream:domain (decision F2-PUBLISHER). <see cref="OccupancyStreamMaxLength"/>
/// is the approximate MAXLEN of stream:occupancy: an entry trimmed before it is read is not lost,
/// because the event keeps <c>pending</c> and the republisher sends it again (failure case 8 of
/// F3-PLAN); the value is fixed in the formative run (Q9). <see cref="OccupancyPublishTimeout"/>
/// bounds the whole publish on the request path (failure case 6): StackExchange.Redis has no
/// per-command timeout, and a paused Redis would otherwise hold each request for the connection's
/// async timeout.
/// </summary>
public sealed record RedisStreamSettings
{
    public const string SectionName = "Redis:Streams";

    public string DomainStreamKey { get; init; } = "stream:domain";

    public long DomainStreamMaxLength { get; init; } = 50_000;

    public string OccupancyStreamKey { get; init; } = "stream:occupancy";

    public long OccupancyStreamMaxLength { get; init; } = 100_000;

    public TimeSpan OccupancyPublishTimeout { get; init; } = TimeSpan.FromSeconds(1);
}
