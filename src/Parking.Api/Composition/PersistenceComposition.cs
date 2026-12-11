using Parking.Infrastructure.Mongo;
using Parking.Infrastructure.Postgres;
using Parking.Infrastructure.Redis;

namespace Parking.Api.Composition;

/// <summary>
/// The only place where <c>Persistence:Variant</c> selects infrastructure
/// (.claude/rules/architecture.md).
/// </summary>
internal static class PersistenceComposition
{
    public const string ReadinessTag = "ready";

    private static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(3);

    public static IServiceCollection AddPersistence(this IServiceCollection services, IConfiguration configuration)
    {
        var variant = ReadVariant(configuration);

        switch (variant)
        {
            case PersistenceVariant.H:
                services.AddPostgresInfrastructure(Required(configuration, "Postgres"), ReadinessTag, CheckTimeout);
                // Registered before the infrastructure, whose TryAdd keeps the default only when none is configured.
                services.AddSingleton(configuration.GetSection(MongoSettings.SectionName).Get<MongoSettings>() ?? new MongoSettings());
                services.AddMongoInfrastructure(Required(configuration, "Mongo"), ReadinessTag, CheckTimeout, configuration["Mongo:TlsCaFile"]);
                services.AddSingleton(configuration.GetSection(RedisStreamSettings.SectionName).Get<RedisStreamSettings>() ?? new RedisStreamSettings());
                services.AddSingleton(configuration.GetSection(RedisAvailabilitySettings.SectionName).Get<RedisAvailabilitySettings>() ?? new RedisAvailabilitySettings());
                services.AddRedisInfrastructure(
                    Required(configuration, "Redis"), ReadinessTag, CheckTimeout, configuration["Redis:TlsCaFile"],
                    // The API reads availability on a connection of its own: on the one its XADDs use, the replies of the
                    // reads waited with them (F5-E3-READS).
                    separateReads: true);
                if (configuration.GetValue<bool>("Redis:ProfileCommands"))
                {
                    services.AddRedisCommandProfiling();
                }

                // MongoDB first, then stream:occupancy (spec section 7.1).
                services.AddOccupancyStreamPublishing();
                // Ingestion needs the variant's event store; V-MG wires it with the rest of that variant.
                services.AddIngestion();
                break;
            case PersistenceVariant.VPG:
                services.AddPostgresInfrastructure(Required(configuration, "Postgres"), ReadinessTag, CheckTimeout);
                // Events, slot states, availability and a command's effects in PostgreSQL; no bus (Q1).
                services.AddPostgresMonolithicIngestion();
                services.AddPostgresMonolithicAvailability();
                services.AddPostgresMonolithicCommands();
                services.AddIngestion();
                break;
            case PersistenceVariant.VMG:
                services.AddSingleton(configuration.GetSection(MongoSettings.SectionName).Get<MongoSettings>() ?? new MongoSettings());
                services.AddMongoInfrastructure(Required(configuration, "Mongo"), ReadinessTag, CheckTimeout, configuration["Mongo:TlsCaFile"]);
                // The same in MongoDB alone, with multi-document transactions; no bus (Q1).
                services.AddMongoMonolithicIngestion();
                services.AddMongoMonolithicAvailability();
                services.AddMongoMonolithicCommands();
                services.AddMongoMonolithicAnalytics();
                services.AddIngestion();
                break;
            default:
                throw new InvalidOperationException($"Unsupported persistence variant '{variant}'.");
        }

        return services;
    }

    private static PersistenceVariant ReadVariant(IConfiguration configuration)
    {
        // Names only: Enum.TryParse would also accept numbers such as "1".
        var value = configuration["Persistence:Variant"];
        return Enum.GetNames<PersistenceVariant>().Contains(value, StringComparer.Ordinal)
            ? Enum.Parse<PersistenceVariant>(value!)
            : throw new InvalidOperationException(
                $"Persistence:Variant must be one of {string.Join(", ", Enum.GetNames<PersistenceVariant>())}; got '{value}'.");
    }

    private static string Required(IConfiguration configuration, string name)
    {
        var value = configuration.GetConnectionString(name);
        return string.IsNullOrWhiteSpace(value)
            ? throw new InvalidOperationException($"ConnectionStrings:{name} is required by the configured persistence variant.")
            : value;
    }
}
