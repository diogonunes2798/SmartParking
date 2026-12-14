extern alias seeder;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;
using Npgsql;
using Parking.IntegrationTests.Api;
using Parking.IntegrationTests.Fixtures;
using seeder::Parking.Seeder;

namespace Parking.IntegrationTests.Seeder;

/// <summary>
/// The seeding tool's services on a PostgreSQL and a MongoDB database of their own, with the
/// personal data keys of the test APIs and the simulated clock placed where the test wants "now".
/// </summary>
internal sealed class SeederWorld : IAsyncDisposable
{
    /// <summary>The end of the window of every seeded history.</summary>
    public static readonly DateTimeOffset WindowEnd = new(2027, 4, 1, 0, 0, 0, TimeSpan.Zero);

    private readonly ServiceProvider services;
    private readonly NpgsqlDataSource? dataSource;
    private readonly IMongoDatabase database;

    private SeederWorld(string variant, ServiceProvider services, NpgsqlDataSource? dataSource, IMongoDatabase database) =>
        (Variant, this.services, this.dataSource, this.database) = (variant, services, dataSource, database);

    /// <summary>H, VPG or VMG: the tables and collections a world has are the variant's.</summary>
    public string Variant { get; }

    public IServiceProvider Services => services;

    public IMongoDatabase Mongo => database;

    public IMongoCollection<BsonDocument> Events => database.GetCollection<BsonDocument>("occupancy_events");

    /// <param name="now">Where the simulated clock starts; one minute past the window's end by default.</param>
    /// <param name="variant">H, VPG (no MongoDB database is used) or VMG (no PostgreSQL database is created).</param>
    /// <param name="configure">Replaces services of the tool, to inject a condition the test needs.</param>
    public static async Task<SeederWorld> CreateAsync(
        PostgresFixture postgres, MongoFixture mongo, DateTimeOffset? now = null, string variant = "H",
        Action<IServiceCollection>? configure = null)
    {
        var name = $"seeder_{Guid.CreateVersion7():N}";
        // A small pool: every test database keeps its own, and the server has 100 connections for the assembly.
        var connectionString = variant switch
        {
            "H" => await postgres.CreateMigratedDatabaseAsync(name, TestContext.Current.CancellationToken) + ";Maximum Pool Size=3",
            "VPG" => await postgres.CreateMonolithicDatabaseAsync(name, TestContext.Current.CancellationToken) + ";Maximum Pool Size=3",
            _ => null,
        };
        var values = new Dictionary<string, string?>(PersonalDataTestKeys.Settings())
        {
            ["Persistence:Variant"] = variant,
            ["ConnectionStrings:Postgres"] = connectionString,
            ["ConnectionStrings:Mongo"] = mongo.ConnectionString,
            ["Mongo:Database"] = name,
            ["Clock:Offset"] = ((now ?? WindowEnd.AddMinutes(1)) - DateTimeOffset.UtcNow).ToString("c"),
        };
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        var collection = new ServiceCollection().AddSeeder(configuration);
        configure?.Invoke(collection);
        var services = collection.BuildServiceProvider(
            new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
        return new SeederWorld(
            variant, services, connectionString is null ? null : NpgsqlDataSource.Create(connectionString), mongo.Client.GetDatabase(name));
    }

    private NpgsqlDataSource Source => dataSource ?? throw new InvalidOperationException($"Variant {Variant} has no PostgreSQL database.");

    public async Task<T> ScalarAsync<T>(string sql)
    {
        await using var command = Source.CreateCommand(sql);
        return (T)(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
    }

    public async Task<List<object[]>> RowsAsync(string sql)
    {
        await using var command = Source.CreateCommand(sql);
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        var rows = new List<object[]>();
        while (await reader.ReadAsync(TestContext.Current.CancellationToken))
        {
            var row = new object[reader.FieldCount];
            reader.GetValues(row);
            rows.Add(row);
        }

        return rows;
    }

    public async ValueTask DisposeAsync()
    {
        if (dataSource is not null)
        {
            await dataSource.DisposeAsync();
        }

        await services.DisposeAsync();
    }
}
