using System.Net;
using System.Net.Http.Json;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Api.Configuration;

/// <summary>
/// RF-06, tariffs: immutable prices; no overlap within a zone; PUT only sets or brings
/// forward validTo (decision F2-TAR); validity cannot start or end in the past (F2-TAR2).
/// Instants are relative to the API clock, so the tests do not expire with the calendar.
/// </summary>
[Trait("Category", "Integration")]
public abstract class TariffEndpointsScenarios(ApiFactory factory)
{
    private readonly ITestDatabase postgres = factory.Database;

    /// <summary>The start of a day after the API's "now": in the future, in whole seconds.</summary>
    private DateTimeOffset From => factory.Clock.GetUtcNow().UtcDateTime.Date.AddDays(2);

    [Fact]
    public async Task Create_ValidTariff_Returns201AndWritesOutbox()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = OperatorApi.Client(factory);
        var zoneId = Guid.CreateVersion7();

        using var response = await client.PostAsJsonAsync("/api/v1/tariffs", Body(zoneId, From, null), ct);

        var tariff = await OperatorApi.CreatedAsync(response, ct);
        var id = tariff.GetProperty("id").GetGuid();
        Assert.Equal(2.00m, tariff.GetProperty("pricePerHour").GetDecimal());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, tariff.GetProperty("validTo").ValueKind);
        Assert.Equal(["created:Tariff:true"], await OperatorApi.AuditActionsAsync(postgres, id, ct));
        if (!factory.PublishesDomainEvents)
        {
            Assert.Empty(await OperatorApi.OutboxForAsync(postgres, "tariffId", id, ct));
            return;
        }

        var (type, payload) = Assert.Single(await OperatorApi.OutboxForAsync(postgres, "tariffId", id, ct));
        Assert.Equal("tariffs.changed", type);
        Assert.Equal(zoneId, payload.GetProperty("zoneId").GetGuid());
        Assert.Equal(15.00m, payload.GetProperty("maximumPerPeriod").GetDecimal());
    }

    [Fact]
    public async Task Create_OverlappingVersionInZone_Returns409Overlap()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = OperatorApi.Client(factory);
        var zoneId = Guid.CreateVersion7();
        await CreateAsync(client, zoneId, From, null, ct);

        using var response = await client.PostAsJsonAsync("/api/v1/tariffs", Body(zoneId, From.AddDays(28), null), ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.Conflict, "tariffs.overlap", ct);
    }

    [Theory]
    [InlineData(null, -0.01, 0, 1)]      // negative price
    [InlineData(null, 2, 3, 2.99)]       // maximum below minimum
    [InlineData(0, 2, 1, 15)]            // validTo not after validFrom
    public async Task Create_InvalidBody_Returns400ValidationFailed(int? validToDays, double price, double minimum, double maximum)
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = OperatorApi.Client(factory);
        var body = new
        {
            zoneId = Guid.CreateVersion7(),
            validFrom = From,
            validTo = validToDays is { } days ? From.AddDays(days) : (DateTimeOffset?)null,
            pricePerHour = (decimal)price,
            minimumPerPeriod = (decimal)minimum,
            maximumPerPeriod = (decimal)maximum,
        };

        using var response = await client.PostAsJsonAsync("/api/v1/tariffs", body, ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.BadRequest, "validation-failed", ct);
    }

    [Fact]
    public async Task Create_NonUtcValidFrom_Returns400ValidationFailed()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = OperatorApi.Client(factory);
        var lisbonSummer = new DateTimeOffset(From.UtcDateTime.AddHours(1).Ticks, TimeSpan.FromHours(1));

        using var response = await client.PostAsJsonAsync("/api/v1/tariffs", Body(Guid.CreateVersion7(), lisbonSummer, null), ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.BadRequest, "validation-failed", ct);
    }

    [Fact]
    public async Task Create_ValidFromInThePast_Returns409InvalidValidity()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = OperatorApi.Client(factory);

        using var response = await client.PostAsJsonAsync(
            "/api/v1/tariffs", Body(Guid.CreateVersion7(), factory.Clock.GetUtcNow().AddMinutes(-1), null), ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.Conflict, "tariffs.invalid-validity", ct);
    }

    [Fact]
    public async Task Update_ValidToInThePast_Returns409InvalidValidity()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = OperatorApi.Client(factory);
        var now = factory.Clock.GetUtcNow();
        var id = await CreateAsync(client, Guid.CreateVersion7(), now, null, ct);
        factory.Clock.Advance(TimeSpan.FromHours(2));

        using var response = await client.PutAsJsonAsync($"/api/v1/tariffs/{id}", new { validTo = now.AddHours(1) }, ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.Conflict, "tariffs.invalid-validity", ct);
    }

    [Fact]
    public async Task Update_EndThenCreateNextVersion_BothSucceed()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = OperatorApi.Client(factory);
        var zoneId = Guid.CreateVersion7();
        var current = await CreateAsync(client, zoneId, From, null, ct);
        var next = From.AddDays(28);

        using var end = await client.PutAsJsonAsync($"/api/v1/tariffs/{current}", new { validTo = next }, ct);
        using var created = await client.PostAsJsonAsync("/api/v1/tariffs", Body(zoneId, next, null), ct);

        var ended = await OperatorApi.OkAsync(end, ct);
        Assert.Equal(next, ended.GetProperty("validTo").GetDateTimeOffset());
        Assert.Equal(2, ended.GetProperty("version").GetInt64());
        Assert.Equal(2.00m, ended.GetProperty("pricePerHour").GetDecimal());
        await OperatorApi.CreatedAsync(created, ct);
    }

    [Fact]
    public async Task Update_LaterValidTo_Returns409InvalidValidity()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = OperatorApi.Client(factory);
        var id = await CreateAsync(client, Guid.CreateVersion7(), From, From.AddDays(28), ct);

        using var response = await client.PutAsJsonAsync($"/api/v1/tariffs/{id}", new { validTo = From.AddDays(56) }, ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.Conflict, "tariffs.invalid-validity", ct);
    }

    [Fact]
    public async Task Update_UnknownTariff_Returns404()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = OperatorApi.Client(factory);

        using var response = await client.PutAsJsonAsync($"/api/v1/tariffs/{Guid.CreateVersion7()}", new { validTo = From }, ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.NotFound, "not-found", ct);
    }

    [Fact]
    public async Task List_ByZone_ReturnsVersionsInOrder()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = OperatorApi.Client(factory);
        var zoneId = Guid.CreateVersion7();
        var later = await CreateAsync(client, zoneId, From.AddDays(28), null, ct);
        var earlier = await CreateAsync(client, zoneId, From, From.AddDays(28), ct);
        await CreateAsync(client, Guid.CreateVersion7(), From, null, ct);

        using var response = await client.GetAsync($"/api/v1/tariffs?zoneId={zoneId}", ct);

        var tariffs = await OperatorApi.OkAsync(response, ct);
        Assert.Equal([earlier, later], tariffs.EnumerateArray().Select(tariff => tariff.GetProperty("id").GetGuid()));
    }

    [Fact]
    public async Task List_WithoutZoneId_Returns400ValidationFailed()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = OperatorApi.Client(factory);

        using var response = await client.GetAsync("/api/v1/tariffs", ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.BadRequest, "validation-failed", ct);
    }

    [Fact]
    public async Task Get_UnknownTariff_Returns404()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = OperatorApi.Client(factory);

        using var response = await client.GetAsync($"/api/v1/tariffs/{Guid.CreateVersion7()}", ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.NotFound, "not-found", ct);
    }

    private static object Body(Guid zoneId, DateTimeOffset validFrom, DateTimeOffset? validTo) => new
    {
        zoneId,
        validFrom,
        validTo,
        pricePerHour = 2.00m,
        minimumPerPeriod = 1.00m,
        maximumPerPeriod = 15.00m,
    };

    private static async Task<Guid> CreateAsync(HttpClient client, Guid zoneId, DateTimeOffset validFrom, DateTimeOffset? validTo, CancellationToken ct)
    {
        using var response = await client.PostAsJsonAsync("/api/v1/tariffs", Body(zoneId, validFrom, validTo), ct);
        return (await OperatorApi.CreatedAsync(response, ct)).GetProperty("id").GetGuid();
    }
}
