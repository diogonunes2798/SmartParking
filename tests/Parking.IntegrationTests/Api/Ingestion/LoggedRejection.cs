namespace Parking.IntegrationTests.Api.Ingestion;

/// <summary>A rejected message as it was recorded.</summary>
public sealed record LoggedRejection(
    string Code,
    IReadOnlyList<string> ErrorFields,
    string Body,
    long BodyLength,
    bool Truncated,
    bool HasReceivedAt);
