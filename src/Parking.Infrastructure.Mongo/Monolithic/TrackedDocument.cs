using MongoDB.Bson;

namespace Parking.Infrastructure.Mongo.Monolithic;

/// <summary>
/// An entity read to be changed, or added, with what the store held when it was read. The commit writes it
/// only if its revision is still the one read.
/// </summary>
internal sealed class TrackedDocument
{
    public required string Collection { get; init; }

    public required object Entity { get; init; }

    /// <summary>The entity as it was last stored; null until it has been.</summary>
    public BsonDocument? Stored { get; set; }

    public long Revision { get; set; }

    /// <summary>Written even if unchanged, so that two commands that read it cannot both commit.</summary>
    public bool Touch { get; set; }

    public bool IsNew => Stored is null;

    public BsonDocument Current() => Entity.ToBsonDocument(Entity.GetType());
}
