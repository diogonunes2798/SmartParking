using Microsoft.AspNetCore.Hosting;
using Parking.IntegrationTests.Api.Ingestion;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Api;

/// <summary>The API in variant V-PG over a database of its own, with everything else as <see cref="ApiFactory"/>.</summary>
public sealed class VpgApiFactory(PostgresFixture postgres, MongoFixture mongo, RedisFixture redis)
    : ApiFactory(postgres, mongo, redis), IAsyncLifetime
{
    private readonly PostgresFixture server = postgres;
    private VpgDatabase database = null!;

    public override ITestDatabase Database => database;

    public override bool PublishesDomainEvents => false;

    public override IIngestionLog IngestionLog => new PostgresIngestionLog(database);

    public async ValueTask InitializeAsync() => database = await VpgDatabase.CreateAsync(server, CancellationToken.None);

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        if (database is not null)
        {
            await database.DisposeAsync();
        }
    }

    protected override void ConfigureVariant(IWebHostBuilder builder)
    {
        builder.UseSetting("Persistence:Variant", "VPG");
        builder.UseSetting("ConnectionStrings:Postgres", database.AppConnectionString);
    }
}
