using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MongoDB.Driver;
using Parking.Application.Analytics;
using Parking.Application.Ingestion;
using Parking.Application.Lifecycle;
using Parking.Application.Projection;
using Parking.Application.Republishing;
using Parking.Application.Security;
using Parking.Infrastructure.Mongo.Analytics;
using Parking.Infrastructure.Mongo.Archive;
using Parking.Infrastructure.Mongo.Ingestion;

namespace Parking.Infrastructure.Mongo;

public static class MongoServiceCollectionExtensions
{
    /// <summary>
    /// Registers the MongoDB client, the application database (<see cref="MongoSettings"/>; a
    /// configured instance registered earlier wins), the ingestion stores, the index initializer (run in the background at startup) and the readiness check.
    /// </summary>
    public static IServiceCollection AddMongoInfrastructure(
        this IServiceCollection services, string connectionString, string readinessTag, TimeSpan checkTimeout, string? tlsCaFile = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        var clientSettings = MongoClientSettings.FromConnectionString(connectionString);
        if (!string.IsNullOrWhiteSpace(tlsCaFile))
        {
            // Mongo:TlsCaFile (RNF-06). The C# driver silently ignores tlsCAFile in the connection string, so the
            // CA is applied here; the callback keeps the host name check (CaTrust). FromFile throws if the file is missing.
            var trust = CaTrust.FromFile(tlsCaFile);
            clientSettings.SslSettings = new SslSettings { ServerCertificateValidationCallback = trust.Validate };
        }

        services.AddSingleton<IMongoClient>(_ => new MongoClient(clientSettings));
        services.TryAddSingleton(new MongoSettings());
        services.AddSingleton(provider =>
        {
            var settings = provider.GetRequiredService<MongoSettings>();
            return provider.GetRequiredService<IMongoClient>().GetDatabase(settings.Database, new MongoDatabaseSettings
            {
                // mongodb.md: w: majority, j: true from configuration; reads from the primary.
                WriteConcern = settings.WriteConcern.ToWriteConcern(),
                ReadPreference = ReadPreference.Primary,
            });
        });
        services.AddSingleton<MongoIndexInitializer>();
        services.AddHostedService<MongoIndexWorker>();
        services.AddSingleton<IOccupancyEventStore, MongoOccupancyEventStore>();
        services.AddSingleton<IRejectedEventStore, MongoRejectedEventStore>();
        services.AddSingleton<IPendingEvents, MongoPendingEvents>();
        services.AddSingleton<IStalePendingEvents, MongoStalePendingEvents>();
        services.AddSingleton<IOccupancyHistory, MongoOccupancyHistory>();
        services.AddHealthChecks()
            .AddCheck<MongoHealthCheck>("mongo", failureStatus: null, tags: [readinessTag], timeout: checkTimeout);

        return services;
    }

    /// <summary>The bulk load of a history (F5-PLAN). Only the seeding tool calls it.</summary>
    public static IServiceCollection AddMongoEventImport(this IServiceCollection services)
    {
        services.AddSingleton<IOccupancyEventImport, MongoOccupancyEventImport>();
        return services;
    }

    /// <summary>
    /// The lifecycle's access to the events and its compressed files (spec section 7.4). Only the
    /// Workers host calls it; the file archive needs <see cref="LifecycleSettings.ArchiveDirectory"/>
    /// when it is used, which is only when the lifecycle is enabled.
    /// </summary>
    public static IServiceCollection AddMongoArchive(this IServiceCollection services)
    {
        services.AddSingleton<IArchivableEvents, MongoArchivableEvents>();
        services.AddSingleton<IEventArchive, GzipEventArchive>();
        return services;
    }
}
