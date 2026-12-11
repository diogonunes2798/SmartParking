using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Bson.Serialization.Serializers;
using Parking.Domain.Parks;

namespace Parking.Infrastructure.Mongo.Monolithic;

/// <summary>A location as the 2dsphere index reads it: a GeoJSON point, longitude first.</summary>
internal sealed class GeoJsonPointSerializer : SerializerBase<GeoLocation>
{
    public override void Serialize(BsonSerializationContext context, BsonSerializationArgs args, GeoLocation value) =>
        BsonDocumentSerializer.Instance.Serialize(
            context,
            new BsonDocument { { "type", "Point" }, { "coordinates", new BsonArray { value.Longitude, value.Latitude } } });

    public override GeoLocation Deserialize(BsonDeserializationContext context, BsonDeserializationArgs args)
    {
        var coordinates = BsonDocumentSerializer.Instance.Deserialize(context)["coordinates"].AsBsonArray;
        return new GeoLocation(coordinates[1].AsDouble, coordinates[0].AsDouble);
    }
}
