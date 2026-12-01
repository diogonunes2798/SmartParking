using MongoDB.Driver;

namespace Parking.Infrastructure.Mongo;

/// <summary>
/// <c>w: majority</c> with <c>j: true</c> (mongodb.md). Step 5 of F3 moves it to configuration and
/// covers it with a test.
/// </summary>
internal static class MongoWriteConcerns
{
    public static WriteConcern MajorityJournaled { get; } = WriteConcern.WMajority.With(journal: true);
}
