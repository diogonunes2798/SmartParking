namespace Parking.IntegrationTests.Nearby;

public sealed record Found(Guid Id, string Name, long DistanceM, Dictionary<string, long> Free, long Total);
