using Microsoft.Extensions.DependencyInjection;
using Parking.Infrastructure.Redis;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Api;

/// <summary>F5-E3-READS: the API of variant H asks for the separate read connection.</summary>
[Trait("Category", "Integration")]
public sealed class ReadConnectionCompositionTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public void Services_VariantH_ReadsOnAConnectionOtherThanTheMainOne()
    {
        var main = factory.Services.GetRequiredService<RedisConnection>();

        var reads = factory.Services.GetRequiredKeyedService<RedisConnection>(RedisConnectionKeys.Reads);

        Assert.NotSame(main, reads);
    }
}
