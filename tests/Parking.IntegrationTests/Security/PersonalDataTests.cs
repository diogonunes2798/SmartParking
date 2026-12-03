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
/// L2, personal data (spec sections 5, 9 and 12; Q7, Q15, Q16; F4-SEC): encrypted at rest, in no
/// other store or log, and gone after erasure while the financial records stay. The real Data
/// Protection with a throw-away certificate; stores of its own so everything can be read.
/// </summary>
[Trait("Category", "Integration")]
public sealed class PersonalDataTests(PostgresFixture postgres, MongoFixture mongo, RedisFixture sharedRedis, RebuildRedisFixture redis)
    : IClassFixture<RebuildRedisFixture>
{
    private const string Name = "Zebedeu Quintanilha-7731";
    private const string Email = "zq.7731@example.test";
    private const string Plate = "zz-77 qx";
    private static readonly string[] Plaintexts = [Name, "Quintanilha", Email, "zq.7731", Plate, "ZZ77QX", "zz77qx"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("Scenario", "L2")]
    public async Task PersonalData_StoredEncryptedAndErased_KeepsTheFinancialRecords()
    {
        await using var scene = await Scene.CreateAsync(postgres, mongo, sharedRedis, redis);
        var driver = await scene.DriverAsync(Name, Email, Plate);
        await scene.PaidSessionAsync(driver);

        var user = await scene.UserRowAsync(driver.UserId);
        var vehicle = await scene.VehicleRowAsync(driver.VehicleId);
        string[] secrets = [user.Name!, user.Email!, vehicle.Plate!, vehicle.Index!];
        var before = await scene.DumpAsync();
        var records = await scene.FinancialRecordsAsync();

        // The dump does read the stores and the logs: it finds the ciphertexts where they belong, and only there.
        Assert.NotEmpty(scene.LogEntries);
        Assert.All(secrets, secret => Assert.Contains(secret, before.Postgres, StringComparison.Ordinal));
        Assert.All(secrets, secret => Assert.DoesNotContain(secret, before.Elsewhere, StringComparison.Ordinal));
        Assert.Contains(driver.UserId.ToString(), before.Elsewhere, StringComparison.Ordinal);
        Assert.All(Plaintexts, text => Assert.DoesNotContain(text, before.All, StringComparison.OrdinalIgnoreCase));
        Assert.Equal((Name, Email, Plate), (scene.Unprotect(user.Name!), scene.Unprotect(user.Email!), scene.Unprotect(vehicle.Plate!)));
        Assert.Equal([driver.VehicleId], await scene.FindByPlateAsync("ZZ77QX"));

        using var response = await scene.EraseAsync(driver.UserId);
        await scene.SettleAsync();

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var after = await scene.DumpAsync();
        Assert.All(secrets, secret => Assert.DoesNotContain(secret, after.All, StringComparison.Ordinal));
        Assert.All(Plaintexts, text => Assert.DoesNotContain(text, after.All, StringComparison.OrdinalIgnoreCase));
        var erased = await scene.UserRowAsync(driver.UserId);
        var cleared = await scene.VehicleRowAsync(driver.VehicleId);
        Assert.Equal((null, null), (erased.Name, erased.Email));
        Assert.Equal((null, null), (cleared.Plate, cleared.Index));
        Assert.Empty(await scene.FindByPlateAsync("ZZ77QX"));
        Assert.Equal(records, await scene.FinancialRecordsAsync());
        // Both consumers record the new message types, or the reconciler would republish them for ever (Q10).
        Assert.Equal(["users.personal-data-erased:2", "users.registered:2", "vehicles.added:2"], await scene.UserMessageReceiptsAsync());
        Assert.Contains("\"action\":\"erased\"", after.Postgres, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Scenario", "L2")]
    public async Task Erase_UnknownRepeatedOrWithAnOpenSession_Answers404Or204()
    {
        await using var scene = await Scene.CreateAsync(postgres, mongo, sharedRedis, redis);
        var driver = await scene.DriverAsync(Name, Email, Plate);
        var sessionId = await scene.OpenSessionAsync(driver);

        using var unknown = await scene.EraseAsync(Guid.CreateVersion7());
        using var first = await scene.EraseAsync(driver.UserId);
        using var second = await scene.EraseAsync(driver.UserId);
        using var session = await driver.Client.GetAsync($"/api/v1/sessions/{sessionId}", Ct);

        await ProblemAssertions.AssertProblemAsync(unknown, HttpStatusCode.NotFound, "not-found", Ct);
        Assert.Equal((HttpStatusCode.NoContent, HttpStatusCode.NoContent), (first.StatusCode, second.StatusCode));
        Assert.Equal(HttpStatusCode.OK, session.StatusCode);
        Assert.Contains("\"Open\"", await session.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Scenario", "L2")]
    public async Task Erase_WithAVehicleAddedWhileItRuns_LeavesNoPlateOnceItSucceeds()
    {
        await using var scene = await Scene.CreateAsync(postgres, mongo, sharedRedis, redis);
        var driver = await scene.DriverAsync(Name, Email, Plate);
        await using var scope = scene.Services.CreateAsyncScope();
        var added = false;
        var directory = new InterleavingUserDirectory(
            scope.ServiceProvider.GetRequiredService<IUserDirectory>(),
            afterListingTheVehicles: async () => added = (await scene.AddVehicleAsync(driver.UserId, "aa-11 bb")).IsSuccess);
        var erase = ActivatorUtilities.CreateInstance<ErasePersonalData>(scope.ServiceProvider, directory);

        var first = await erase.HandleAsync(driver.UserId, null, Ct);
        if (!first.IsSuccess)
        {
            // The erasure that lost is told so, and asked again.
            Assert.Equal("stale-version", first.Error!.Code);
            using var retry = await scene.EraseAsync(driver.UserId);
            Assert.Equal(HttpStatusCode.NoContent, retry.StatusCode);
        }

        Assert.True(added);
        Assert.Equal(0, await scene.PlatesOfAsync(driver.UserId));
    }

    [Fact]
    [Trait("Scenario", "L2")]
    public async Task AddVehicle_WithTheUserErasedWhileItRuns_DoesNotBringThePersonalDataBack()
    {
        await using var scene = await Scene.CreateAsync(postgres, mongo, sharedRedis, redis);
        var driver = await scene.DriverAsync(Name, Email, Plate);
        await using var scope = scene.Services.CreateAsyncScope();
        var directory = new InterleavingUserDirectory(
            scope.ServiceProvider.GetRequiredService<IUserDirectory>(),
            afterReadingTheUser: async () =>
            {
                using var erased = await scene.EraseAsync(driver.UserId);
                Assert.Equal(HttpStatusCode.NoContent, erased.StatusCode);
            });
        var add = ActivatorUtilities.CreateInstance<AddVehicle>(scope.ServiceProvider, directory);

        var result = await add.HandleAsync(driver.UserId, VehicleType.Car, "aa-11 bb", null, Ct);

        // Whether the vehicle is refused or kept, what the erasure removed stays removed.
        Assert.True(result.IsSuccess || result.Error!.Code == "stale-version");
        var user = await scene.UserRowAsync(driver.UserId);
        Assert.Equal((null, null), (user.Name, user.Email));
    }

    [Theory]
    [Trait("Scenario", "L2")]
    [InlineData(null, HttpStatusCode.Unauthorized)]
    [InlineData("Driver", HttpStatusCode.Forbidden)]
    [InlineData("ParkOperator", HttpStatusCode.Forbidden)]
    [InlineData("MunicipalManager", HttpStatusCode.Forbidden)]
    [InlineData("Sensor", HttpStatusCode.Forbidden)]
    public async Task Erase_WithoutTheAdminRole_IsRefused(string? role, HttpStatusCode expected)
    {
        await using var scene = await Scene.CreateAsync(postgres, mongo, sharedRedis, redis);
        var driver = await scene.DriverAsync(Name, Email, Plate);
        using var client = scene.Client(role);

        using var response = await client.DeleteAsync($"/api/v1/users/{driver.UserId}/personal-data", Ct);

        Assert.Equal(expected, response.StatusCode);
        Assert.NotNull((await scene.UserRowAsync(driver.UserId)).Name);
    }

    [Fact]
    [Trait("Scenario", "L2")]
    public async Task KeyRing_IsEncryptedAndReadByAnotherInstance()
    {
        await using var scene = await Scene.CreateAsync(postgres, mongo, sharedRedis, redis);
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

    internal sealed record Driver(Guid UserId, Guid VehicleId, Guid PaymentMethodId, HttpClient Client);

    internal sealed record Dump(string Postgres, string Elsewhere)
    {
        public string All => Postgres + "\n" + Elsewhere;
    }

    /// <summary>The API and the workers on stores of their own, with both hosts' logs captured.</summary>
    private sealed class Scene : IAsyncDisposable
    {
        private readonly MongoFixture mongo;
        private readonly RebuildRedisFixture redis;
        private readonly RebuildWorld world;
        private readonly ApiFactory factory;
        private readonly WebApplicationFactory<Program> api;
        private readonly CapturedLogs logs;

        private Scene(
            MongoFixture mongo, RebuildRedisFixture redis, RebuildWorld world, ApiFactory factory, WebApplicationFactory<Program> api, CapturedLogs logs)
        {
            (this.mongo, this.redis, this.world, this.factory, this.api, this.logs) = (mongo, redis, world, factory, api, logs);
        }

        public IServiceProvider Services => api.Services;

        public IReadOnlyCollection<string> LogEntries => logs.Entries;

        public static async Task<Scene> CreateAsync(PostgresFixture postgres, MongoFixture mongo, RedisFixture sharedRedis, RebuildRedisFixture redis)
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

        public HttpClient Client(string? role, Guid? subject = null)
        {
            var client = api.CreateClient();
            if (role is not null)
            {
                client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", factory.Tokens.Create([role], subject: subject));
            }

            return client;
        }

        public async Task<Driver> DriverAsync(string name, string email, string plate)
        {
            await using var scope = api.Services.CreateAsyncScope();
            var user = await scope.ServiceProvider.GetRequiredService<RegisterDriver>().HandleAsync(name, email, null, Ct);
            var vehicle = await scope.ServiceProvider.GetRequiredService<AddVehicle>().HandleAsync(user.Value.Id, VehicleType.Car, plate, null, Ct);
            var method = PaymentMethod.Create(user.Value.Id, PaymentMethodType.Card, "tok_test_visa");
            scope.ServiceProvider.GetRequiredService<IUserDirectory>().AddPaymentMethod(method);
            Assert.True((await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().CommitAsync(Ct)).IsCommitted);
            return new Driver(user.Value.Id, vehicle.Value.Id, method.Id, Client("Driver", user.Value.Id));
        }

        public async Task<Result<Vehicle>> AddVehicleAsync(Guid userId, string plate)
        {
            await using var scope = api.Services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<AddVehicle>().HandleAsync(userId, VehicleType.Car, plate, null, Ct);
        }

        /// <summary>How many of the user's vehicles still hold a plate or its index.</summary>
        public async Task<long> PlatesOfAsync(Guid userId)
        {
            await using var command = world.DataSource.CreateCommand(
                "SELECT count(*) FROM core.vehicles WHERE user_id = $1 AND (encrypted_plate IS NOT NULL OR plate_index IS NOT NULL)");
            command.Parameters.AddWithValue(userId);
            return (long)(await command.ExecuteScalarAsync(Ct))!;
        }

        public async Task<Guid> OpenSessionAsync(Driver driver)
        {
            using var operatorClient = Client("ParkOperator");
            var zoneId = Guid.CreateVersion7();
            var parkId = await OperatorApi.CreateParkAsync(operatorClient, Ct, zoneId);
            using var slotResponse = await operatorClient.PostAsJsonAsync("/api/v1/slots", new { parkId, code = "P-1", vehicleType = "Car" }, Ct);
            var slotId = (await OperatorApi.CreatedAsync(slotResponse, Ct)).GetProperty("id").GetGuid();
            using var tariff = await operatorClient.PostAsJsonAsync(
                "/api/v1/tariffs",
                new { zoneId, validFrom = factory.Clock.GetUtcNow(), validTo = (DateTimeOffset?)null, pricePerHour = 2.00m, minimumPerPeriod = 1.00m, maximumPerPeriod = 15.00m },
                Ct);
            await OperatorApi.CreatedAsync(tariff, Ct);
            await world.EventOnSlotAsync(parkId, slotId, "occupied");
            using var opened = await driver.Client.PostAsJsonAsync(
                "/api/v1/sessions", new { slotId, vehicleId = driver.VehicleId, plannedEndAt = factory.Clock.GetUtcNow().AddHours(1) }, Ct);
            return (await OperatorApi.CreatedAsync(opened, Ct)).GetProperty("id").GetGuid();
        }

        public async Task PaidSessionAsync(Driver driver)
        {
            var sessionId = await OpenSessionAsync(driver);
            factory.Clock.Advance(TimeSpan.FromMinutes(30));
            using var closed = await driver.Client.PostAsJsonAsync($"/api/v1/sessions/{sessionId}/close", new { paymentMethodId = driver.PaymentMethodId }, Ct);
            Assert.Equal(HttpStatusCode.OK, closed.StatusCode);
            await SettleAsync();
        }

        public async Task SettleAsync()
        {
            // The API's clock stamped the messages; the publisher's must not be behind it.
            world.Clock.SetUtcNow(factory.Clock.GetUtcNow().AddMinutes(1) > world.Clock.GetUtcNow() ? factory.Clock.GetUtcNow().AddMinutes(1) : world.Clock.GetUtcNow());
            await world.SettleAsync();
        }

        public async Task<HttpResponseMessage> EraseAsync(Guid userId)
        {
            using var admin = Client("Admin");
            return await admin.DeleteAsync($"/api/v1/users/{userId}/personal-data", Ct);
        }

        public string Unprotect(string value) => api.Services.GetRequiredService<IPersonalDataProtector>().Unprotect(value);

        public async Task<IReadOnlyList<Guid>> FindByPlateAsync(string normalised)
        {
            await using var scope = api.Services.CreateAsyncScope();
            var index = scope.ServiceProvider.GetRequiredService<IPlateIndex>().Compute(normalised);
            return await scope.ServiceProvider.GetRequiredService<IUserDirectory>().FindVehicleIdsByPlateIndexAsync(index, Ct);
        }

        public async Task<(string? Name, string? Email)> UserRowAsync(Guid id) =>
            await RowAsync("SELECT encrypted_name, encrypted_email FROM core.users WHERE id = $1", id);

        public async Task<(string? Plate, string? Index)> VehicleRowAsync(Guid id) =>
            await RowAsync("SELECT encrypted_plate, plate_index FROM core.vehicles WHERE id = $1", id);

        /// <summary>Each user or vehicle message of the outbox with the number of consumers that recorded it.</summary>
        public async Task<IReadOnlyList<string>> UserMessageReceiptsAsync()
        {
            await using var command = world.DataSource.CreateCommand(
                "SELECT o.type || ':' || count(i.consumer) FROM messaging.outbox o LEFT JOIN messaging.inbox i ON i.message_id = o.id WHERE o.type LIKE 'users.%' OR o.type LIKE 'vehicles.%' GROUP BY o.id, o.type ORDER BY o.type");
            await using var reader = await command.ExecuteReaderAsync(Ct);
            var receipts = new List<string>();
            while (await reader.ReadAsync(Ct))
            {
                receipts.Add(reader.GetString(0));
            }

            return receipts;
        }

        public async Task<string> FinancialRecordsAsync() =>
            await TableAsync("core.sessions") + await TableAsync("core.payments");

        /// <summary>Everything the application stores or logs, as text.</summary>
        public async Task<Dump> DumpAsync()
        {
            var tables = new List<string>();
            await using (var command = world.DataSource.CreateCommand(
                "SELECT table_schema || '.' || table_name FROM information_schema.tables WHERE table_schema IN ('core', 'audit', 'messaging', 'analytics') AND table_type = 'BASE TABLE' ORDER BY 1"))
            await using (var reader = await command.ExecuteReaderAsync(Ct))
            {
                while (await reader.ReadAsync(Ct))
                {
                    tables.Add(reader.GetString(0));
                }
            }

            var relational = new StringBuilder();
            foreach (var table in tables)
            {
                relational.AppendLine(await TableAsync(table));
            }

            var elsewhere = new StringBuilder();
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

            foreach (var entry in logs.Entries)
            {
                elsewhere.AppendLine(entry);
            }

            return new Dump(relational.ToString(), elsewhere.ToString());
        }

        public async ValueTask DisposeAsync()
        {
            await api.DisposeAsync();
            await factory.DisposeAsync();
            await world.DisposeAsync();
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

        private async Task<string> TableAsync(string table)
        {
            // Names come from the catalogue or from this file, never from input.
            await using var command = world.DataSource.CreateCommand($"SELECT coalesce(string_agg(row_to_json(t)::text, E'\\n' ORDER BY row_to_json(t)::text), '') FROM {table} t");
            return (string)(await command.ExecuteScalarAsync(Ct))!;
        }

        private async Task<(string?, string?)> RowAsync(string sql, Guid id)
        {
            await using var command = world.DataSource.CreateCommand(sql);
            command.Parameters.AddWithValue(id);
            await using var reader = await command.ExecuteReaderAsync(Ct);
            Assert.True(await reader.ReadAsync(Ct));
            return (reader.IsDBNull(0) ? null : reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetString(1));
        }
    }
}
