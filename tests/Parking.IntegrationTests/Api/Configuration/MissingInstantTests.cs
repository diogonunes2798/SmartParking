using System.Net;
using System.Net.Http.Json;

namespace Parking.IntegrationTests.Api.Configuration;

/// <summary>
/// A required instant that is missing from the JSON binds to DateTimeOffset's default
/// (0001-01-01, offset zero); it must answer 400, not become a tariff valid since year 1.
/// </summary>
[Trait("Category", "Integration")]
public sealed class MissingInstantTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task CreateTariff_WithoutValidFrom_Returns400ValidationFailed()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = OperatorApi.Client(factory);

        using var response = await client.PostAsJsonAsync(
            "/api/v1/tariffs", new { zoneId = Guid.CreateVersion7(), pricePerHour = 2.00m, minimumPerPeriod = 1.00m, maximumPerPeriod = 15.00m }, ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.BadRequest, "validation-failed", ct);
    }

    [Fact]
    public async Task EndTariff_WithoutValidTo_Returns400ValidationFailed()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = OperatorApi.Client(factory);
        using var created = await client.PostAsJsonAsync("/api/v1/tariffs", new
        {
            zoneId = Guid.CreateVersion7(),
            validFrom = factory.Clock.GetUtcNow().UtcDateTime.Date.AddDays(2),
            pricePerHour = 2.00m,
            minimumPerPeriod = 1.00m,
            maximumPerPeriod = 15.00m,
        }, ct);
        var id = (await OperatorApi.CreatedAsync(created, ct)).GetProperty("id").GetGuid();

        using var response = await client.PutAsJsonAsync($"/api/v1/tariffs/{id}", new { }, ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.BadRequest, "validation-failed", ct);
    }
}
