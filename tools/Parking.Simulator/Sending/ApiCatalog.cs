using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Parking.Simulator.Sending;

/// <summary>Registers parks, slots and sensors through the operator API.</summary>
internal sealed class ApiCatalog(HttpClient api, string operatorToken)
{
    public Task<Guid> CreateParkAsync(string name, int capacity, CancellationToken cancellationToken) =>
        CreateAsync("/api/v1/parks", new
        {
            name,
            latitude = 38.7107,
            longitude = -9.1366,
            capacity,
            type = "Garage",
            operatorId = Guid.CreateVersion7(),
            zoneId = Guid.CreateVersion7(),
        }, cancellationToken);

    /// <summary>A new Car slot with its active sensor.</summary>
    public async Task<LoadSensor> RegisterAsync(Guid parkId, string code, string type, CancellationToken cancellationToken)
    {
        var slotId = await CreateAsync("/api/v1/slots", new { parkId, code, vehicleType = "Car" }, cancellationToken);
        var sensorId = await CreateAsync("/api/v1/sensors", new { slotId, model = type, firmware = "1.0.0" }, cancellationToken);
        return new LoadSensor(slotId, sensorId, type);
    }

    private async Task<Guid> CreateAsync(string path, object body, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", operatorToken);
        using var response = await api.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        var created = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
        return created.GetProperty("id").GetGuid();
    }
}
