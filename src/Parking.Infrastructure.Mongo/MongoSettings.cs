namespace Parking.Infrastructure.Mongo;

/// <summary>Configuration section <c>Mongo</c>.</summary>
public sealed record MongoSettings
{
    public const string SectionName = "Mongo";

    public string Database { get; init; } = "parking";

    public MongoWriteConcernSettings WriteConcern { get; init; } = new();
}
