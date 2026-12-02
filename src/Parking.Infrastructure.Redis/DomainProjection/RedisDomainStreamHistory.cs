using System.Globalization;
using Parking.Application.DomainProjection;

namespace Parking.Infrastructure.Redis.DomainProjection;

/// <summary>The first entry of stream:domain; the part of its id before the dash is Redis's time in ms.</summary>
internal sealed class RedisDomainStreamHistory(RedisConnection connection, RedisStreamSettings streams) : IDomainStreamHistory
{
    public async Task<long?> OldestEntryMsAsync(CancellationToken cancellationToken)
    {
        var db = (await connection.GetAsync(cancellationToken)).GetDatabase();
        var first = await db.StreamRangeAsync(streams.DomainStreamKey, count: 1).WaitAsync(cancellationToken);
        if (first.Length == 0)
        {
            return null;
        }

        var id = first[0].Id.ToString();
        return long.Parse(id.AsSpan(0, id.IndexOf('-', StringComparison.Ordinal)), CultureInfo.InvariantCulture);
    }
}
