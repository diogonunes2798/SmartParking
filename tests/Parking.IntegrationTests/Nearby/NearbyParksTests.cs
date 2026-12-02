using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Parking.IntegrationTests.Api;
using Parking.IntegrationTests.Api.Configuration;
using Parking.IntegrationTests.Fixtures;
using Parking.IntegrationTests.Rebuild;

namespace Parking.IntegrationTests.Nearby;

/// <summary>
/// L1 (spec section 12; RF-04; F4-NEARBY): radius queries at known positions return the parks and
/// the order of a reference computed here with the haversine formula. Every park inside is at most
/// 90 % of the radius away and every park outside at least 110 %, so the answer does not depend on
/// which Earth model an engine uses. A Redis and databases of its own: the geography is one key.
/// </summary>
[Trait("Category", "Integration")]
public sealed class NearbyParksTests(PostgresFixture postgres, MongoFixture mongo, RedisFixture sharedRedis, RebuildRedisFixture redis)
    : IClassFixture<RebuildRedisFixture>
{
    private const double Latitude = 38.7107;
    private const double Longitude = -9.1366;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("Scenario", "L1")]
    public async Task Get_ByDistance_ReturnsTheParksInTheRadiusNearestFirst()
    {
        await using var scene = await Scene.CreateAsync(postgres, mongo, sharedRedis, redis);

        var parks = await scene.NearbyAsync("radiusM=1000");

        var expected = new[] { scene.At100 }.Concat(scene.Twins).Concat([scene.At350, scene.At600, scene.At900]).ToList();
        Assert.Equal(expected.Select(park => park.Id), parks.Select(park => park.Id));
        Assert.All(parks.Zip(expected), pair =>
        {
            var reference = Haversine(pair.Second.Latitude, pair.Second.Longitude);
            Assert.InRange(pair.First.DistanceM, reference - Math.Max(1, reference * 0.005), reference + Math.Max(1, reference * 0.005));
        });
        Assert.Equal([1L, 3, 3, 0, 5, 3], parks.Select(park => park.Total));
        var mixed = parks.Single(park => park.Id == scene.At600.Id);
        Assert.Equal((4L, 1L, 0L), (mixed.Free["Car"], mixed.Free["Motorcycle"], mixed.Free["Van"]));
        Assert.All(parks, park => Assert.False(string.IsNullOrEmpty(park.Name)));
    }

    [Fact]
    [Trait("Scenario", "L1")]
    public async Task Get_ByAvailability_ReturnsTheMostFreeFirstThenTheNearest()
    {
        await using var scene = await Scene.CreateAsync(postgres, mongo, sharedRedis, redis);

        var parks = await scene.NearbyAsync("radiusM=1000&sort=availability");

        // 5 free; then 3 free by distance (the two at 200 m by id, then 900 m); then 1; then 0.
        var expected = new[] { scene.At600 }.Concat(scene.Twins).Concat([scene.At900, scene.At100, scene.At350]);
        Assert.Equal(expected.Select(park => park.Id), parks.Select(park => park.Id));
    }

    [Theory]
    [Trait("Scenario", "L1")]
    [InlineData(150, 1)]
    [InlineData(1000, 6)]
    [InlineData(1700, 8)]
    [InlineData(10000, 9)]
    public async Task Get_AnyRadius_ReturnsExactlyTheParksWithinIt(int radius, int expected)
    {
        await using var scene = await Scene.CreateAsync(postgres, mongo, sharedRedis, redis);

        var parks = await scene.NearbyAsync($"radiusM={radius}&sort=distance");

        Assert.Equal(expected, parks.Count);
        Assert.Equal(
            scene.All.Where(park => Haversine(park.Latitude, park.Longitude) <= radius).Select(park => park.Id).Order(),
            parks.Select(park => park.Id).Order());
    }

    [Fact]
    public async Task Get_NoParkAround_Returns200WithAnEmptyList()
    {
        await using var scene = await Scene.CreateAsync(postgres, mongo, sharedRedis, redis, seed: false);

        Assert.Empty(await scene.NearbyAsync("radiusM=500"));
    }

    [Fact]
    public async Task Get_ParkAtTheLatitudeLimit_IsProjectedAndFound()
    {
        await using var scene = await Scene.CreateAsync(postgres, mongo, sharedRedis, redis, seed: false);
        var park = await scene.AddParkAsync(85.05112878, Longitude, slots: 1);
        await scene.SettleAsync();

        using var response = await scene.Driver.GetAsync($"/api/v1/parks/nearby?lat=85.05112878&lon={Longitude.ToString(System.Globalization.CultureInfo.InvariantCulture)}&radiusM=100", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var found = (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("parks");
        Assert.Equal(park.Id, Assert.Single(found.EnumerateArray()).GetProperty("parkId").GetGuid());
    }

    [Fact]
    public async Task Get_StateNotReady_Returns503AvailabilityRebuilding()
    {
        await using var scene = await Scene.CreateAsync(postgres, mongo, sharedRedis, redis);
        await scene.World.Redis.KeyDeleteAsync("state:ready");

        using var response = await scene.Driver.GetAsync("/api/v1/parks/nearby?lat=38.7107&lon=-9.1366&radiusM=1000", Ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.ServiceUnavailable, "availability.rebuilding", Ct);
    }

    [Theory]
    [InlineData("lon=-9.1&radiusM=100")]
    [InlineData("lat=38.7&radiusM=100")]
    [InlineData("lat=38.7&lon=-9.1")]
    [InlineData("lat=86&lon=-9.1&radiusM=100")]
    [InlineData("lat=38.7&lon=181&radiusM=100")]
    [InlineData("lat=NaN&lon=-9.1&radiusM=100")]
    [InlineData("lat=abc&lon=-9.1&radiusM=100")]
    [InlineData("lat=38.7&lon=-9.1&radiusM=0")]
    [InlineData("lat=38.7&lon=-9.1&radiusM=10001")]
    [InlineData("lat=38.7&lon=-9.1&radiusM=100&sort=price")]
    [InlineData("lat=38.7&lon=-9.1&radiusM=100&sort=1")]
    public async Task Get_InvalidQuery_Returns400ValidationFailed(string query)
    {
        await using var scene = await Scene.CreateAsync(postgres, mongo, sharedRedis, redis, seed: false);

        using var response = await scene.Driver.GetAsync($"/api/v1/parks/nearby?{query}", Ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.BadRequest, "validation-failed", Ct);
    }

    [Theory]
    [InlineData(null, HttpStatusCode.Unauthorized)]
    [InlineData("Sensor", HttpStatusCode.Forbidden)]
    [InlineData("ParkOperator", HttpStatusCode.Forbidden)]
    public async Task Get_WithoutTheDriverRole_IsRefused(string? role, HttpStatusCode expected)
    {
        await using var scene = await Scene.CreateAsync(postgres, mongo, sharedRedis, redis, seed: false);
        using var client = scene.Client(role);

        using var response = await client.GetAsync("/api/v1/parks/nearby?lat=38.7107&lon=-9.1366&radiusM=1000", Ct);

        Assert.Equal(expected, response.StatusCode);
    }

    private static double Haversine(double latitude, double longitude)
    {
        const double EarthRadius = 6_371_008.8;
        static double Radians(double degrees) => degrees * Math.PI / 180;
        var a = Math.Pow(Math.Sin(Radians(latitude - Latitude) / 2), 2)
            + (Math.Cos(Radians(Latitude)) * Math.Cos(Radians(latitude)) * Math.Pow(Math.Sin(Radians(longitude - Longitude) / 2), 2));
        return 2 * EarthRadius * Math.Asin(Math.Sqrt(a));
    }

    internal sealed record SeededPark(Guid Id, double Latitude, double Longitude);

    internal sealed record Found(Guid Id, string Name, long DistanceM, Dictionary<string, long> Free, long Total);

    /// <summary>The API and the workers on the same stores; parks are created through the API, then published and projected.</summary>
    internal sealed class Scene : IAsyncDisposable
    {
        private readonly ApiFactory factory;
        private readonly WebApplicationFactory<Program> api;

        private Scene(RebuildWorld world, ApiFactory factory, WebApplicationFactory<Program> api)
        {
            (World, this.factory, this.api) = (world, factory, api);
            Driver = Client("Driver");
        }

        public RebuildWorld World { get; }

        public HttpClient Driver { get; }

        public List<SeededPark> All { get; } = [];

        public SeededPark At100 { get; private set; } = null!;

        /// <summary>Two parks at the same coordinates, 200 m away, in id order.</summary>
        public List<SeededPark> Twins { get; private set; } = [];

        public SeededPark At350 { get; private set; } = null!;

        public SeededPark At600 { get; private set; } = null!;

        public SeededPark At900 { get; private set; } = null!;

        public static async Task<Scene> CreateAsync(
            PostgresFixture postgres, MongoFixture mongo, RedisFixture sharedRedis, RebuildRedisFixture redis, bool seed = true)
        {
            var world = await RebuildWorld.CreateAsync(postgres, mongo, redis);
            var factory = new ApiFactory(postgres, mongo, sharedRedis);
            var api = factory.WithWebHostBuilder(builder => builder
                .UseSetting("ConnectionStrings:Postgres", world.PostgresConnectionString)
                .UseSetting("ConnectionStrings:Redis", redis.ConnectionString)
                .UseSetting("Mongo:Database", world.MongoDatabase));
            var scene = new Scene(world, factory, api);
            if (seed)
            {
                await scene.SeedAsync();
            }

            await world.Redis.StringSetAsync("state:ready", "1");
            return scene;
        }

        public HttpClient Client(string? role)
        {
            var client = api.CreateClient();
            if (role is not null)
            {
                client.DefaultRequestHeaders.Authorization = new("Bearer", factory.Tokens.Create([role]));
            }

            return client;
        }

        public async Task<SeededPark> AddParkAsync(double latitude, double longitude, int slots, int motorcycles = 0)
        {
            using var operatorClient = Client("ParkOperator");
            var body = new
            {
                name = $"Park {All.Count}",
                latitude,
                longitude,
                capacity = 10,
                type = "Garage",
                operatorId = Guid.CreateVersion7(),
                zoneId = Guid.CreateVersion7(),
            };
            using var created = await operatorClient.PostAsJsonAsync("/api/v1/parks", body, Ct);
            var park = new SeededPark((await OperatorApi.CreatedAsync(created, Ct)).GetProperty("id").GetGuid(), latitude, longitude);
            for (var i = 0; i < slots + motorcycles; i++)
            {
                using var slot = await operatorClient.PostAsJsonAsync(
                    "/api/v1/slots", new { parkId = park.Id, code = $"S-{i}", vehicleType = i < slots ? "Car" : "Motorcycle" }, Ct);
                await OperatorApi.CreatedAsync(slot, Ct);
            }

            All.Add(park);
            return park;
        }

        public async Task SettleAsync()
        {
            await World.PublishAsync();
            await World.DrainDomainAsync();
        }

        public async Task<List<Found>> NearbyAsync(string query)
        {
            using var response = await Driver.GetAsync($"/api/v1/parks/nearby?lat=38.7107&lon=-9.1366&{query}", Ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var body = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
            return [.. body.GetProperty("parks").EnumerateArray().Select(park => new Found(
                park.GetProperty("parkId").GetGuid(),
                park.GetProperty("name").GetString()!,
                park.GetProperty("distanceM").GetInt64(),
                park.GetProperty("free").EnumerateObject().ToDictionary(entry => entry.Name, entry => entry.Value.GetInt64()),
                park.GetProperty("total").GetInt64()))];
        }

        public async ValueTask DisposeAsync()
        {
            Driver.Dispose();
            await api.DisposeAsync();
            await factory.DisposeAsync();
            await World.DisposeAsync();
        }

        /// <summary>
        /// Nine parks in different directions: 100, 200 (twice), 350, 600 and 900 m inside 1 km,
        /// 1100, 1500 and 3000 m outside. Free slots: 1, 3, 3, 0, 5, 3. Farther parks are created
        /// first, so the order of creation is not the order of the answer.
        /// </summary>
        private async Task SeedAsync()
        {
            await AtAsync(3000, 200, slots: 2);
            await AtAsync(1500, 300, slots: 9);
            await AtAsync(1100, 30, slots: 9);
            At900 = await AtAsync(900, 120, slots: 3);
            At600 = await AtAsync(600, 250, slots: 4, motorcycles: 1);
            At350 = await AtAsync(350, 330, slots: 1);
            var first = await AtAsync(200, 60, slots: 3);
            var second = await AddParkAsync(first.Latitude, first.Longitude, slots: 3);
            Twins = [.. new[] { first, second }.OrderBy(park => park.Id)];
            At100 = await AtAsync(100, 170, slots: 1);

            await SettleAsync();
            // The one slot at 350 m is occupied.
            var full = await FirstSlotAsync(At350.Id);
            await World.EventOnSlotAsync(At350.Id, full, "occupied");
            await World.DrainOccupancyAsync();
        }

        private Task<SeededPark> AtAsync(double metres, double bearing, int slots, int motorcycles = 0)
        {
            var radians = bearing * Math.PI / 180;
            return AddParkAsync(
                Latitude + (metres * Math.Cos(radians) / 111_320),
                Longitude + (metres * Math.Sin(radians) / (111_320 * Math.Cos(Latitude * Math.PI / 180))),
                slots,
                motorcycles);
        }

        private async Task<Guid> FirstSlotAsync(Guid parkId)
        {
            await using var command = World.DataSource.CreateCommand("SELECT id FROM core.slots WHERE park_id = $1");
            command.Parameters.AddWithValue(parkId);
            return (Guid)(await command.ExecuteScalarAsync(Ct))!;
        }
    }
}
