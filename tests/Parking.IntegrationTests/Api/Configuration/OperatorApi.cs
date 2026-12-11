using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Api.Configuration;

/// <summary>HTTP helpers for the RF-06 endpoints, plus direct reads of audit and outbox rows.</summary>
internal static class OperatorApi
{
    public static HttpClient Client(ApiFactory factory, string role = "ParkOperator")
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", factory.Tokens.Create([role]));
        return client;
    }

    public static async Task<JsonElement> CreatedAsync(HttpResponseMessage response, CancellationToken ct)
    {
        Assert.Equal(System.Net.HttpStatusCode.Created, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        Assert.Equal($"/api/v1/{Segment(response)}/{body.GetProperty("id").GetGuid()}", response.Headers.Location?.OriginalString);
        return body;
    }

    public static async Task<JsonElement> OkAsync(HttpResponseMessage response, CancellationToken ct)
    {
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>(ct);
    }

    public static async Task<Guid> CreateParkAsync(HttpClient client, CancellationToken ct, Guid? zoneId = null)
    {
        using var response = await client.PostAsJsonAsync("/api/v1/parks", ParkBody(zoneId: zoneId), ct);
        return (await CreatedAsync(response, ct)).GetProperty("id").GetGuid();
    }

    public static object ParkBody(string name = "Baixa", int capacity = 100, double latitude = 38.7107, Guid? zoneId = null) => new
    {
        name,
        latitude,
        longitude = -9.1366,
        capacity,
        type = "Garage",
        operatorId = Guid.CreateVersion7(),
        zoneId = zoneId ?? Guid.CreateVersion7(),
    };

    /// <summary>
    /// Type and payload of the outbox events of one entity. The API clock may not move between
    /// requests, so ties on the instant sort by the entity version (version 7 ids are not
    /// monotonic within a millisecond).
    /// </summary>
    public static async Task<List<(string Type, JsonElement Payload)>> OutboxForAsync(
        ITestDatabase postgres, string idProperty, Guid entityId, CancellationToken ct)
    {
        await using var command = postgres.DataSource.CreateCommand(
            $"SELECT type, payload::text FROM messaging.outbox WHERE payload->>'{idProperty}' = $1 ORDER BY occurred_at, (payload->>'version')::bigint");
        command.Parameters.AddWithValue(entityId.ToString());
        await using var reader = await command.ExecuteReaderAsync(ct);

        var messages = new List<(string, JsonElement)>();
        while (await reader.ReadAsync(ct))
        {
            messages.Add((reader.GetString(0), JsonDocument.Parse(reader.GetString(1)).RootElement.Clone()));
        }

        return messages;
    }

    public static async Task<long> OutboxRowsAsync(ITestDatabase postgres, CancellationToken ct)
    {
        await using var command = postgres.DataSource.CreateCommand("SELECT count(*) FROM messaging.outbox");
        return (long)(await command.ExecuteScalarAsync(ct))!;
    }

    public static async Task<List<string>> AuditActionsAsync(ITestDatabase postgres, Guid entityId, CancellationToken ct)
    {
        await using var command = postgres.DataSource.CreateCommand(
            "SELECT action || ':' || entity_type || ':' || (actor_id IS NOT NULL) FROM audit.entries WHERE entity_id = $1 ORDER BY occurred_at, (data->>'version')::bigint NULLS FIRST, id");
        command.Parameters.AddWithValue(entityId);
        await using var reader = await command.ExecuteReaderAsync(ct);

        var actions = new List<string>();
        while (await reader.ReadAsync(ct))
        {
            actions.Add(reader.GetString(0));
        }

        return actions;
    }

    private static string Segment(HttpResponseMessage response) =>
        response.RequestMessage!.RequestUri!.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries)[2];
}
