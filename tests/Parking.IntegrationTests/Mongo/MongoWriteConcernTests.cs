using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Driver;
using Parking.IntegrationTests.Api;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Mongo;

/// <summary>
/// mongodb.md, Write concern: <c>w: majority</c> and <c>j: true</c> are set explicitly from
/// configuration, with a <c>wtimeout</c> so a missing majority answers 503 instead of blocking,
/// and reads go to the primary. Checked on the database the API itself resolves.
/// </summary>
[Trait("Category", "Integration")]
public sealed class MongoWriteConcernTests(PostgresFixture postgres, MongoFixture mongo, RedisFixture redis)
{
    [Fact]
    public async Task Database_DefaultConfiguration_IsMajorityJournaledFromPrimary()
    {
        await using var factory = new ApiFactory(postgres, mongo, redis);

        var database = factory.Services.GetRequiredService<IMongoDatabase>();

        Assert.Equal(WriteConcern.WMajority.W, database.Settings.WriteConcern.W);
        Assert.True(database.Settings.WriteConcern.Journal);
        Assert.Equal(TimeSpan.FromSeconds(5), database.Settings.WriteConcern.WTimeout);
        Assert.Equal(ReadPreference.Primary, database.Settings.ReadPreference);
    }

    [Fact]
    public async Task Database_ConfiguredTimeout_IsApplied()
    {
        await using var factory = new ApiFactory(postgres, mongo, redis);
        await using var configured = factory.WithWebHostBuilder(builder => builder.UseSetting("Mongo:WriteConcern:Timeout", "00:00:02"));

        var database = configured.Services.GetRequiredService<IMongoDatabase>();

        Assert.Equal(TimeSpan.FromSeconds(2), database.Settings.WriteConcern.WTimeout);
        Assert.Equal(WriteConcern.WMajority.W, database.Settings.WriteConcern.W);
        Assert.True(database.Settings.WriteConcern.Journal);
    }
}
