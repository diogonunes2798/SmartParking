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
    private readonly NpgsqlDataSource dataSource;
    private readonly IMongoDatabase database;

    private SeederWorld(ServiceProvider services, NpgsqlDataSource dataSource, IMongoDatabase database) =>
        (this.services, this.dataSource, this.database) = (services, dataSource, database);

    public IServiceProvider Services => services;

    public IMongoCollection<BsonDocument> Events => database.GetCollection<BsonDocument>("occupancy_events");

    /// <param name="now">Where the simulated clock starts; one minute past the window's end by default.</param>
    public static async Task<SeederWorld> CreateAsync(PostgresFixture postgres, MongoFixture mongo, DateTimeOffset? now = null)
    {
        var name = $"seeder_{Guid.CreateVersion7():N}";
        // A small pool: every test database keeps its own, and the server has 100 connections for the assembly.
        var connectionString = await postgres.CreateMigratedDatabaseAsync(name, TestContext.Current.CancellationToken) + ";Maximum Pool Size=3";
        var values = new Dictionary<string, string?>(PersonalDataTestKeys.Settings())
        {
            ["Persistence:Variant"] = "H",
            ["ConnectionStrings:Postgres"] = connectionString,
            ["ConnectionStrings:Mongo"] = mongo.ConnectionString,
            ["Mongo:Database"] = name,
            ["Clock:Offset"] = ((now ?? WindowEnd.AddMinutes(1)) - DateTimeOffset.UtcNow).ToString("c"),
        };
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        var services = new ServiceCollection().AddSeeder(configuration).BuildServiceProvider(
            new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
        return new SeederWorld(services, NpgsqlDataSource.Create(connectionString), mongo.Client.GetDatabase(name));
    }

    public async Task<T> ScalarAsync<T>(string sql)
    {
        await using var command = dataSource.CreateCommand(sql);
        return (T)(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
    }

    public async Task<List<object[]>> RowsAsync(string sql)
    {
        await using var command = dataSource.CreateCommand(sql);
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
        await dataSource.DisposeAsync();
        await services.DisposeAsync();
    }
}
