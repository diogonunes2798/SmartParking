using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Parking.IntegrationTests.Api;
using Parking.IntegrationTests.Api.Configuration;

namespace Parking.IntegrationTests.Nearby;

public abstract class NearbyParksScenarios
{
    internal const double Latitude = 38.7107;
    internal const double Longitude = -9.1366;

    protected static CancellationToken Ct => TestContext.Current.CancellationToken;

    protected abstract Task<NearbyScene> SceneAsync(bool seed = true);

    [Fact]
    [Trait("Scenario", "L1")]
    public async Task Get_ByDistance_ReturnsTheParksInTheRadiusNearestFirst()
    {
        await using var scene = await SceneAsync();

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
        await using var scene = await SceneAsync();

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
        await using var scene = await SceneAsync();

        var parks = await scene.NearbyAsync($"radiusM={radius}&sort=distance");

        Assert.Equal(expected, parks.Count);
        Assert.Equal(
            scene.All.Where(park => Haversine(park.Latitude, park.Longitude) <= radius).Select(park => park.Id).Order(),
            parks.Select(park => park.Id).Order());
    }

    [Fact]
    public async Task Get_NoParkAround_Returns200WithAnEmptyList()
    {
        await using var scene = await SceneAsync(seed: false);

        Assert.Empty(await scene.NearbyAsync("radiusM=500"));
    }

    [Fact]
    public async Task Get_ParkAtTheLatitudeLimit_IsProjectedAndFound()
    {
        await using var scene = await SceneAsync(seed: false);
        var park = await scene.AddParkAsync(85.05112878, Longitude, slots: 1);
        await scene.SettleAsync();

        using var response = await scene.Driver.GetAsync($"/api/v1/parks/nearby?lat=85.05112878&lon={Longitude.ToString(System.Globalization.CultureInfo.InvariantCulture)}&radiusM=100", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var found = (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("parks");
        Assert.Equal(park.Id, Assert.Single(found.EnumerateArray()).GetProperty("parkId").GetGuid());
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
        await using var scene = await SceneAsync(seed: false);

        using var response = await scene.Driver.GetAsync($"/api/v1/parks/nearby?{query}", Ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.BadRequest, "validation-failed", Ct);
    }

    [Theory]
    [InlineData(null, HttpStatusCode.Unauthorized)]
    [InlineData("Sensor", HttpStatusCode.Forbidden)]
    [InlineData("ParkOperator", HttpStatusCode.Forbidden)]
    public async Task Get_WithoutTheDriverRole_IsRefused(string? role, HttpStatusCode expected)
    {
        await using var scene = await SceneAsync(seed: false);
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
}
