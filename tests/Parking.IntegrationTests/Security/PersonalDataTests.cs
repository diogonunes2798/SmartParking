using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MongoDB.Bson;
using MongoDB.Driver;
using Npgsql;
using Parking.Application.Common;
using Parking.Application.Persistence;
using Parking.Application.Users;
using Parking.Domain.Common;
using Parking.Domain.Users;
using Parking.IntegrationTests.Api;
using Parking.IntegrationTests.Api.Configuration;
using Parking.IntegrationTests.Fixtures;
using Parking.IntegrationTests.Rebuild;
using StackExchange.Redis;

namespace Parking.IntegrationTests.Security;

/// <summary>
/// <see cref="PersonalDataScenarios"/> in variant H, where MongoDB and Redis must stay clear of personal data too.
/// The keys and the plate index, which no variant changes, are checked here.
/// </summary>
[Trait("Category", "Integration")]
public sealed class PersonalDataTests(PostgresFixture postgres, MongoFixture mongo, RedisFixture sharedRedis, RebuildRedisFixture redis)
    : PersonalDataScenarios, IClassFixture<RebuildRedisFixture>
{
    protected override async Task<PersonalDataScene> SceneAsync()
    {
        var logs = new CapturedLogs();
        var world = await RebuildWorld.CreateAsync(
            postgres, mongo, redis, configure: services => services.AddLogging(logging => logging.AddProvider(logs).SetMinimumLevel(LogLevel.Trace)));
        var factory = new ApiFactory(postgres, mongo, sharedRedis);
        var api = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Postgres", world.PostgresConnectionString);
            builder.UseSetting("ConnectionStrings:Redis", redis.ConnectionString);
            builder.UseSetting("Mongo:Database", world.MongoDatabase);
            builder.ConfigureLogging(logging => logging.AddProvider(logs).SetMinimumLevel(LogLevel.Trace));
        });
        await world.Redis.StringSetAsync("state:ready", "1");
        return new Scene(mongo, redis, world, factory, api, logs);
    }

    [Fact]
    [Trait("Scenario", "L2")]
    public async Task KeyRing_IsEncryptedAndReadByAnotherInstance()
    {
        await using var scene = await SceneAsync();
        var protectedName = scene.Services.GetRequiredService<IPersonalDataProtector>().Protect(Name);
        await using var other = new ApiFactory(postgres, mongo, sharedRedis);

        Assert.Equal(Name, other.Services.GetRequiredService<IPersonalDataProtector>().Unprotect(protectedName));
        // The default name depends on the content root, which two deployments need not share.
        Assert.Equal("parking", other.Services.GetRequiredService<IOptions<DataProtectionOptions>>().Value.ApplicationDiscriminator);
        var directory = scene.Services.GetRequiredService<Microsoft.Extensions.Configuration.IConfiguration>()["PersonalData:KeyDirectory"]!;
        var keys = Directory.GetFiles(directory, "key-*.xml");
        Assert.NotEmpty(keys);
        Assert.All(keys, key =>
        {
            var xml = File.ReadAllText(key);
            Assert.Contains("EncryptedData", xml, StringComparison.Ordinal);
            Assert.DoesNotContain("<masterKey", xml, StringComparison.Ordinal);
        });
    }

    [Fact]
    [Trait("Scenario", "L2")]
    public async Task PlateIndex_IsKeyedAndIgnoresTheWriting()
    {
        await using var first = new ApiFactory(postgres, mongo, sharedRedis);
        await using var second = new ApiFactory(postgres, mongo, sharedRedis);
        var otherKey = second.WithWebHostBuilder(builder => builder.UseSetting("PersonalData:PlateIndexKey", new string('k', 40)));
        var index = first.Services.GetRequiredService<IPlateIndex>();

        var value = index.Compute(PlateNumber.Normalise(Plate));

        Assert.Equal(value, index.Compute(PlateNumber.Normalise("ZZ77QX")));
        Assert.NotEqual(value, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("ZZ77QX"))));
        Assert.NotEqual(value, otherKey.Services.GetRequiredService<IPlateIndex>().Compute("ZZ77QX"));
    }

    [Theory]
    [Trait("Scenario", "L2")]
    [InlineData("PersonalData:PlateIndexKey", "too-short")]
    [InlineData("PersonalData:PlateIndexKey", "")]
    [InlineData("PersonalData:Certificate", "")]
    [InlineData("PersonalData:KeyDirectory", "")]
    public async Task Host_WithoutUsableKeys_DoesNotStart(string setting, string value)
    {
        await using var factory = new ApiFactory(postgres, mongo, sharedRedis);
        var broken = factory.WithWebHostBuilder(builder => builder.UseSetting(setting, value));

        Assert.ThrowsAny<Exception>(() => broken.CreateClient());
    }

    private sealed class Scene : PersonalDataScene
    {
        private readonly MongoFixture mongo;
        private readonly RebuildRedisFixture redis;
        private readonly RebuildWorld world;
        private readonly ApiFactory factory;

        public Scene(
            MongoFixture mongo, RebuildRedisFixture redis, RebuildWorld world, ApiFactory factory, WebApplicationFactory<Program> api, CapturedLogs logs)
            : base(factory, api, logs)
        {
            (this.mongo, this.redis, this.world, this.factory) = (mongo, redis, world, factory);
        }

        public override bool OtherStoresNameTheUser => true;

        public override IReadOnlyList<string> ExpectedUserMessageReceipts => ["users.personal-data-erased:2", "users.registered:2", "vehicles.added:2"];

        protected override IPersonalDataProbe Probe => new PostgresPersonalDataProbe(world.DataSource);

        public override async Task SettleAsync()
        {
            // The API's clock stamped the messages; the publisher's must not be behind it.
            world.Clock.SetUtcNow(factory.Clock.GetUtcNow().AddMinutes(1) > world.Clock.GetUtcNow() ? factory.Clock.GetUtcNow().AddMinutes(1) : world.Clock.GetUtcNow());
            await world.SettleAsync();
        }

        public override async ValueTask DisposeAsync()
        {
            await base.DisposeAsync();
            await world.DisposeAsync();
        }

        protected override Task OccupyAsync(Guid parkId, Guid slotId) => world.EventOnSlotAsync(parkId, slotId, "occupied");

        protected override async Task DumpOtherStoresAsync(StringBuilder elsewhere)
        {
            var database = mongo.Client.GetDatabase(world.MongoDatabase);
            foreach (var collection in await (await database.ListCollectionNamesAsync(cancellationToken: Ct)).ToListAsync(Ct))
            {
                foreach (var document in await database.GetCollection<BsonDocument>(collection).Find(new BsonDocument()).ToListAsync(Ct))
                {
                    elsewhere.AppendLine(document.ToJson());
                }
            }

            var server = redis.Connection.GetServer(redis.Connection.GetEndPoints()[0]);
            foreach (var key in server.Keys(pattern: "*"))
            {
                elsewhere.Append(key.ToString()).Append(' ').AppendLine(await RedisValueAsync(key));
            }
        }

        private async Task<string> RedisValueAsync(RedisKey key) => await world.Redis.KeyTypeAsync(key) switch
        {
            RedisType.String => (await world.Redis.StringGetAsync(key)).ToString(),
            RedisType.Hash => string.Join(';', await world.Redis.HashGetAllAsync(key)),
            RedisType.Set => string.Join(';', await world.Redis.SetMembersAsync(key)),
            RedisType.SortedSet => string.Join(';', await world.Redis.SortedSetRangeByRankAsync(key)),
            RedisType.Stream => string.Join(';', (await world.Redis.StreamRangeAsync(key)).SelectMany(entry => entry.Values).Select(pair => $"{pair.Name}={pair.Value}")),
            var other => throw new InvalidOperationException($"Unexpected {other} at {key}."),
        };
    }
}
