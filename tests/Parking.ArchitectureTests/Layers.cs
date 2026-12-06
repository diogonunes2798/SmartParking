namespace Parking.ArchitectureTests;

/// <summary>
/// The dependency rules of spec section 4 and .claude/rules/architecture.md.
/// </summary>
internal static class Layers
{
    public const string Domain = "Parking.Domain";
    public const string Application = "Parking.Application";
    public const string Postgres = "Parking.Infrastructure.Postgres";
    public const string Mongo = "Parking.Infrastructure.Mongo";
    public const string Redis = "Parking.Infrastructure.Redis";
    public const string PersonalData = "Parking.Infrastructure.PersonalData";
    public const string Api = "Parking.Api";
    public const string Workers = "Parking.Workers";
    public const string Telemetry = "Parking.Telemetry";

    public static IReadOnlyList<string> SourceProjects { get; } =
        [Domain, Application, Postgres, Mongo, Redis, PersonalData, Telemetry, Api, Workers];

    /// <summary>Solution projects each source project may reference.</summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<string>> AllowedProjectReferences { get; } =
        new Dictionary<string, IReadOnlyList<string>>
        {
            [Domain] = [],
            [Application] = [Domain],
            [Postgres] = [Domain, Application],
            [Mongo] = [Domain, Application],
            [Redis] = [Domain, Application],
            // Encryption of personal data (F5-H): shared by the API and the seeding tool.
            [PersonalData] = [Domain, Application],
            // Only the hosts reference it (F3 step 12a); it needs only the names of the sources.
            [Telemetry] = [Application],
            [Api] = [Domain, Application, Postgres, Mongo, Redis, PersonalData, Telemetry],
            [Workers] = [Domain, Application, Postgres, Mongo, Redis, Telemetry],
        };

    /// <summary>Package and assembly name prefixes that Domain and Application must not use.</summary>
    public static IReadOnlyList<string> PersistenceAndWebPrefixes { get; } =
        ["Microsoft.EntityFrameworkCore", "Npgsql", "MongoDB", "StackExchange.Redis", "Microsoft.AspNetCore"];

    public static IReadOnlyList<string> CoreProjects { get; } = [Domain, Application];

    public static TheoryData<string> SourceProjectNames => [.. SourceProjects];
}
