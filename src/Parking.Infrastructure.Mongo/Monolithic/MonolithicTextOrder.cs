using MongoDB.Driver;

namespace Parking.Infrastructure.Mongo.Monolithic;

/// <summary>
/// V-MG: text ordered as the relational variants' collation (<c>en_US.utf8</c>) orders it, not by code
/// point: punctuation and case do not come first.
/// </summary>
internal static class MonolithicTextOrder
{
    public static readonly Collation Collation = new("en", alternate: CollationAlternate.Shifted);
}
