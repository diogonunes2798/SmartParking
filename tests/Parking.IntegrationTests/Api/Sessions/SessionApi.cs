using System.Net.Http.Json;
using System.Text.Json;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Api.Sessions;

internal static class SessionApi
{
    public static Task<HttpResponseMessage> OpenAsync(Driver driver, Guid slotId, DateTimeOffset plannedEndAt, CancellationToken ct) =>
        driver.Client.PostAsJsonAsync("/api/v1/sessions", new { slotId, vehicleId = driver.VehicleId, plannedEndAt }, ct);

    public static async Task<Guid> OpenedAsync(Driver driver, Guid slotId, DateTimeOffset plannedEndAt, CancellationToken ct)
    {
        using var response = await OpenAsync(driver, slotId, plannedEndAt, ct);
        Assert.Equal(System.Net.HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("id").GetGuid();
    }

    public static Task<HttpResponseMessage> ExtendAsync(Driver driver, Guid id, DateTimeOffset plannedEndAt, CancellationToken ct) =>
        driver.Client.PostAsJsonAsync($"/api/v1/sessions/{id}/extend", new { plannedEndAt }, ct);

    public static Task<HttpResponseMessage> CloseAsync(Driver driver, Guid id, Guid? paymentMethodId, CancellationToken ct) =>
        driver.Client.PostAsJsonAsync($"/api/v1/sessions/{id}/close", new { paymentMethodId }, ct);

    public static Task<HttpResponseMessage> PayAsync(Driver driver, Guid id, Guid paymentMethodId, CancellationToken ct) =>
        driver.Client.PostAsJsonAsync($"/api/v1/sessions/{id}/payment", new { paymentMethodId }, ct);

    /// <summary>
    /// Outbox types of a session in time order. Events of one command share their instant and
    /// have no order among them (version 7 ids are not monotonic within a millisecond), so ties
    /// sort by type.
    /// </summary>
    public static Task<List<string>> OutboxTypesAsync(ITestDatabase postgres, Guid sessionId, CancellationToken ct) =>
        postgres.OutboxTypesAsync(sessionId, ct);

    public static Task<JsonElement> OutboxPayloadAsync(ITestDatabase postgres, Guid sessionId, string type, CancellationToken ct) =>
        postgres.OutboxPayloadAsync(sessionId, type, ct);

    /// <summary>The payments counted in the revenue of one slot (the month level, which every payment reaches).</summary>
    public static Task<long> RevenuePaymentsAsync(ITestDatabase postgres, Guid slotId, CancellationToken ct) =>
        postgres.RevenuePaymentsAsync(slotId, ct);

    public static Task<long> PaymentsAsync(ITestDatabase postgres, Guid sessionId, CancellationToken ct) =>
        postgres.PaymentsAsync(sessionId, ct);
}
