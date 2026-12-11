using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Parking.IntegrationTests.Api.Configuration;

namespace Parking.IntegrationTests.Nearby;

/// <summary>The parks of scenario L1, created through the API; each variant settles and occupies them its way.</summary>
public abstract class NearbyScene : IAsyncDisposable
{
    protected const double Latitude = NearbyParksScenarios.Latitude;
    protected const double Longitude = NearbyParksScenarios.Longitude;

    private HttpClient? driver;

    protected static CancellationToken Ct => TestContext.Current.CancellationToken;

    public HttpClient Driver => driver ??= Client("Driver");

    public List<SeededPark> All { get; } = [];

    public SeededPark At100 { get; private set; } = null!;

    public List<SeededPark> Twins { get; private set; } = [];

    public SeededPark At350 { get; private set; } = null!;

    public SeededPark At600 { get; private set; } = null!;

    public SeededPark At900 { get; private set; } = null!;

    public abstract HttpClient Client(string? role);

    /// <summary>Makes what was created visible to the queries.</summary>
    public abstract Task SettleAsync();

    /// <summary>Occupies one slot of the park with a sensor event.</summary>
    protected abstract Task OccupyOneSlotAsync(Guid parkId);

    public virtual ValueTask DisposeAsync()
    {
        driver?.Dispose();
        GC.SuppressFinalize(this);
        return ValueTask.CompletedTask;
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

    public async Task SeedAsync()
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
        await OccupyOneSlotAsync(At350.Id);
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
}
