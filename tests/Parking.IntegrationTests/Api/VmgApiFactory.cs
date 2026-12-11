using Microsoft.AspNetCore.Hosting;
using Parking.IntegrationTests.Api.Ingestion;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Api;

/// <summary>The API in variant V-MG over a database of its own, with everything else as <see cref="ApiFactory"/>.</summary>
public sealed class VmgApiFactory(PostgresFixture postgres, MongoFixture mongo, RedisFixture redis)
    : ApiFactory(postgres, mongo, redis)
{
    private readonly VmgDatabase database = new(mongo);

    public override ITestDatabase Database => database;

    public override bool PublishesDomainEvents => false;

    public override IIngestionLog IngestionLog => new MonolithicIngestionLog(database);

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await database.DisposeAsync();
    }

    protected override void ConfigureVariant(IWebHostBuilder builder)
    {
        builder.UseSetting("Persistence:Variant", "VMG");
        builder.UseSetting("Mongo:Database", database.Name);
    }
}
