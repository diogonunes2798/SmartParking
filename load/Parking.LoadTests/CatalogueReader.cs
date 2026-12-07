using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Parking.LoadTests;

/// <summary>
/// Reads the slots and their active sensors of the restored dataset through the operator API, so
/// every event of the load names a slot and a sensor the API knows. Registering nothing: the
/// catalogue is the dataset's.
/// </summary>
internal sealed class CatalogueReader(HttpClient api, TokenSource operatorToken)
{
    private const int Concurrency = 16;

    /// <summary>The ids of the parks, in the order of their names.</summary>
    public async Task<IReadOnlyList<Guid>> ReadParkIdsAsync(CancellationToken cancellationToken) =>
        [.. (await GetAsync("/api/v1/parks", cancellationToken)).EnumerateArray()
            .Select(park => (Name: park.GetProperty("name").GetString()!, Id: park.GetProperty("id").GetGuid()))
            .OrderBy(park => park.Name, StringComparer.Ordinal)
            .Select(park => park.Id)];

    public async Task<IReadOnlyList<LoadSlot>> ReadAsync(CancellationToken cancellationToken)
    {
        var parks = (await GetAsync("/api/v1/parks", cancellationToken)).EnumerateArray()
            .Select(park => (Name: park.GetProperty("name").GetString()!, Id: park.GetProperty("id").GetGuid(), Zone: park.GetProperty("zoneId").GetGuid()))
            .OrderBy(park => park.Name, StringComparer.Ordinal)
            .ToList();
        if (parks.Count == 0)
        {
            throw new InvalidOperationException("The catalogue has no parks: restore a dataset first.");
        }

        // The zone's index is the order of its first park by name, the same on every run.
        var zones = parks.Select(park => park.Zone).Distinct().Select((id, index) => (id, index)).ToDictionary(pair => pair.id, pair => pair.index);

        var slots = new List<(string Park, string Code, Guid Id, int Zone)>();
        foreach (var park in parks)
        {
            foreach (var slot in (await GetAsync($"/api/v1/slots?parkId={park.Id}", cancellationToken)).EnumerateArray())
            {
                slots.Add((park.Name, slot.GetProperty("code").GetString()!, slot.GetProperty("id").GetGuid(), zones[park.Zone]));
            }
        }

        slots.Sort((a, b) => string.CompareOrdinal(a.Park, b.Park) is var byPark and not 0 ? byPark : string.CompareOrdinal(a.Code, b.Code));

        var sensors = new Guid?[slots.Count];
        await Parallel.ForEachAsync(
            Enumerable.Range(0, slots.Count),
            new ParallelOptions { MaxDegreeOfParallelism = Concurrency, CancellationToken = cancellationToken },
            async (index, token) =>
            {
                var found = (await GetAsync($"/api/v1/sensors?slotId={slots[index].Id}", token)).EnumerateArray()
                    .Where(sensor => sensor.GetProperty("status").ValueKind == JsonValueKind.String
                        ? sensor.GetProperty("status").GetString() == "Active"
                        : sensor.GetProperty("status").GetInt32() == 0)
                    .Select(sensor => sensor.GetProperty("id").GetGuid())
                    .ToList();
                sensors[index] = found.Count == 1 ? found[0] : null;
            });

        var without = sensors.Count(sensor => sensor is null);
        if (without > 0)
        {
            throw new InvalidOperationException($"{without} slots have no single active sensor.");
        }

        return [.. slots.Select((slot, index) => new LoadSlot(slot.Id, sensors[index]!.Value, slot.Zone))];
    }

    private async Task<JsonElement> GetAsync(string path, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", operatorToken.Current);
        using var response = await api.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
    }
}
