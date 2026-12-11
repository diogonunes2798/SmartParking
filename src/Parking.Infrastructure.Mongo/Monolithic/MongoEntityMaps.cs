using System.Reflection;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Bson.Serialization.Serializers;
using Parking.Domain.Parks;
using Parking.Domain.Sensors;
using Parking.Domain.Sessions;
using Parking.Domain.Slots;
using Parking.Domain.Tariffs;
using Parking.Domain.Users;

namespace Parking.Infrastructure.Mongo.Monolithic;

/// <summary>
/// How the aggregates become documents, without the domain knowing: camelCase elements, <c>_id</c> as a
/// standard UUID, enums by name, money as Decimal128, instants as UTC dates (milliseconds) and a location
/// as a GeoJSON point. The revision the unit of work keeps (<c>_rev</c>) is not part of the entity.
/// </summary>
internal static class MongoEntityMaps
{
    private static readonly Lock Gate = new();
    private static bool registered;

    public static void Register()
    {
        lock (Gate)
        {
            if (registered)
            {
                return;
            }

            Map<Park>();
            Map<ParkingSlot>();
            Map<Sensor>();
            Map<Tariff>();
            Map<ParkingSession>();
            Map<Payment>();
            Map<User>();
            Map<Vehicle>();
            Map<PaymentMethod>();
            registered = true;
        }
    }

    private static void Map<T>()
        where T : class
    {
        var map = new BsonClassMap<T>();
        map.SetIgnoreExtraElements(true);
        // The entities keep their constructor private: only the domain, and this mapping, create them.
        map.SetCreator(() => (T)Activator.CreateInstance(typeof(T), nonPublic: true)!);
        foreach (var property in typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
        {
            if (property.GetSetMethod(nonPublic: true) is null)
            {
                continue;
            }

            var member = map.MapMember(property).SetElementName(CamelCase(property.Name));
            if (SerializerFor(property.PropertyType) is { } serializer)
            {
                member.SetSerializer(serializer);
            }

            if (property.Name == "Id")
            {
                map.SetIdMember(member);
            }
        }

        BsonClassMap.RegisterClassMap(map);
    }

    private static IBsonSerializer? SerializerFor(Type type)
    {
        if (Nullable.GetUnderlyingType(type) is { } underlying)
        {
            var inner = SerializerFor(underlying);
            return inner is null ? null : (IBsonSerializer)Activator.CreateInstance(typeof(NullableSerializer<>).MakeGenericType(underlying), inner)!;
        }

        if (type == typeof(Guid))
        {
            return new GuidSerializer(GuidRepresentation.Standard);
        }

        if (type == typeof(decimal))
        {
            return new DecimalSerializer(BsonType.Decimal128);
        }

        if (type == typeof(DateTimeOffset))
        {
            return new DateTimeOffsetSerializer(BsonType.DateTime);
        }

        if (type == typeof(GeoLocation))
        {
            return new GeoJsonPointSerializer();
        }

        return type.IsEnum
            ? (IBsonSerializer)Activator.CreateInstance(typeof(EnumSerializer<>).MakeGenericType(type), BsonType.String)!
            : null;
    }

    private static string CamelCase(string name) => string.Concat(char.ToLowerInvariant(name[0]).ToString(), name.AsSpan(1));
}
