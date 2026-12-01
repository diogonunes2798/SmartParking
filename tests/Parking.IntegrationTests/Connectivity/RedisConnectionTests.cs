using Parking.IntegrationTests.Fixtures;
using StackExchange.Redis;

namespace Parking.IntegrationTests.Connectivity;

[Trait("Category", "Integration")]
public sealed class RedisConnectionTests(RedisFixture fixture)
{
    [Fact]
    public async Task StreamAdd_AgainstFixture_AppendsEntryOnRedis8()
    {
        var db = fixture.Connection.GetDatabase();
        var server = fixture.Connection.GetServers()[0];
        var stream = new RedisKey($"connectivity:{Guid.CreateVersion7()}");

        var entryId = await db.StreamAddAsync(stream, "probe", "1");
        var length = await db.StreamLengthAsync(stream);

        Assert.False(entryId.IsNull);
        Assert.Equal(1, length);
        Assert.Equal(8, server.Version.Major);
    }
}
