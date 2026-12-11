using MongoDB.Bson;

namespace Parking.Infrastructure.Mongo.Monolithic;

internal static class MongoFilters
{
    public static BsonBinaryData Uuid(Guid id) => new(id, GuidRepresentation.Standard);

    public static BsonDocument By(string element, Guid id) => new(element, Uuid(id));
}
