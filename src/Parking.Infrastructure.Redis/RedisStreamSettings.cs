namespace Parking.Infrastructure.Redis;

/// <summary>
/// Configuration section <c>Redis:Streams</c>. <see cref="DomainStreamMaxLength"/> is the
/// approximate MAXLEN of stream:domain (decision F2-PUBLISHER).
/// </summary>
public sealed record RedisStreamSettings
{
    public const string SectionName = "Redis:Streams";

    public string DomainStreamKey { get; init; } = "stream:domain";

    public long DomainStreamMaxLength { get; init; } = 50_000;
}
