namespace Parking.Infrastructure.Mongo.Monolithic;

/// <summary>The wait before the next try of a transaction that lost a write conflict: random, and wider with every try, so that many writers of one document spread out.</summary>
internal static class Backoff
{
    public static TimeSpan For(int attempt) =>
        TimeSpan.FromMilliseconds(Random.Shared.Next(2, Math.Min(10 << Math.Min(attempt, 5), 250)));
}
