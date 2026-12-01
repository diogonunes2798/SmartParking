using System.Globalization;
using MongoDB.Driver;

namespace Parking.Infrastructure.Mongo;

/// <summary>
/// Configuration section <c>Mongo:WriteConcern</c> (mongodb.md: <c>w: majority</c> and
/// <c>j: true</c>, set explicitly). <see cref="Timeout"/> is the <c>wtimeout</c>: without it a write
/// that cannot reach a majority blocks indefinitely; with it the API answers 503. MongoDB does not
/// undo a write whose <c>wtimeout</c> expired, so a retry then meets the duplicate key.
/// </summary>
public sealed record MongoWriteConcernSettings
{
    /// <summary><c>majority</c> or a number of members.</summary>
    public string W { get; init; } = "majority";

    public bool Journal { get; init; } = true;

    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(5);

    public WriteConcern ToWriteConcern()
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(Timeout, TimeSpan.Zero, "Mongo:WriteConcern:Timeout");
        return int.TryParse(W, NumberStyles.None, CultureInfo.InvariantCulture, out var members)
            ? new WriteConcern(members, Timeout, fsync: null, Journal)
            : new WriteConcern(W, Timeout, fsync: null, Journal);
    }
}
