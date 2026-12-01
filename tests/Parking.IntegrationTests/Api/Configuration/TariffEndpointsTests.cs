using System.Net;
using System.Net.Http.Json;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Api.Configuration;

/// <summary>
/// RF-06, tariffs: immutable prices; no overlap within a zone; PUT only sets or brings
/// forward validTo (decision F2-TAR).
/// </summary>
[Trait("Category", "Integration")]
public sealed class TariffEndpointsTests(ApiFactory factory, PostgresFixture postgres) : IClassFixture<ApiFactory>
{
    private const string From = "2027-01-04T00:00:00Z";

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
        Assert.Equal(JsonNull, tariff.GetProperty("validTo").ValueKind);
        Assert.Equal(["created:Tariff:true"], await OperatorApi.AuditActionsAsync(postgres, id, ct));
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

        using var response = await client.PostAsJsonAsync("/api/v1/tariffs", Body(zoneId, "2027-02-01T00:00:00Z", null), ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.Conflict, "tariffs.overlap", ct);
    }

    [Theory]
    [InlineData(From, null, -0.01, 0, 1)]                              // negative price
    [InlineData(From, null, 2, 3, 2.99)]                               // maximum below minimum
    [InlineData(From, From, 2, 1, 15)]                                 // validTo not after validFrom
    [InlineData("2027-06-01T00:00:00+01:00", null, 2, 1, 15)]          // not UTC
    public async Task Create_InvalidBody_Returns400ValidationFailed(string validFrom, string? validTo, double price, double minimum, double maximum)
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = OperatorApi.Client(factory);
        var body = new
        {
            zoneId = Guid.CreateVersion7(),
            validFrom,
            validTo,
            pricePerHour = (decimal)price,
            minimumPerPeriod = (decimal)minimum,
            maximumPerPeriod = (decimal)maximum,
        };

        using var response = await client.PostAsJsonAsync("/api/v1/tariffs", body, ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.BadRequest, "validation-failed", ct);
    }

    [Fact]
    public async Task Update_EndThenCreateNextVersion_BothSucceed()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = OperatorApi.Client(factory);
        var zoneId = Guid.CreateVersion7();
        var current = await CreateAsync(client, zoneId, From, null, ct);

        using var end = await client.PutAsJsonAsync($"/api/v1/tariffs/{current}", new { validTo = "2027-02-01T00:00:00Z" }, ct);
        using var next = await client.PostAsJsonAsync("/api/v1/tariffs", Body(zoneId, "2027-02-01T00:00:00Z", null), ct);

        var ended = await OperatorApi.OkAsync(end, ct);
        Assert.Equal(DateTimeOffset.Parse("2027-02-01T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture), ended.GetProperty("validTo").GetDateTimeOffset());
        Assert.Equal(2, ended.GetProperty("version").GetInt64());
        Assert.Equal(2.00m, ended.GetProperty("pricePerHour").GetDecimal());
        await OperatorApi.CreatedAsync(next, ct);
    }

    [Fact]
    public async Task Update_LaterValidTo_Returns409InvalidValidity()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = OperatorApi.Client(factory);
        var id = await CreateAsync(client, Guid.CreateVersion7(), From, "2027-02-01T00:00:00Z", ct);

        using var response = await client.PutAsJsonAsync($"/api/v1/tariffs/{id}", new { validTo = "2027-03-01T00:00:00Z" }, ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.Conflict, "tariffs.invalid-validity", ct);
    }

    [Fact]
    public async Task Update_UnknownTariff_Returns404()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = OperatorApi.Client(factory);

        using var response = await client.PutAsJsonAsync($"/api/v1/tariffs/{Guid.CreateVersion7()}", new { validTo = "2027-02-01T00:00:00Z" }, ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.NotFound, "not-found", ct);
    }

    [Fact]
    public async Task List_ByZone_ReturnsVersionsInOrder()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = OperatorApi.Client(factory);
        var zoneId = Guid.CreateVersion7();
        var later = await CreateAsync(client, zoneId, "2027-02-01T00:00:00Z", null, ct);
        var earlier = await CreateAsync(client, zoneId, From, "2027-02-01T00:00:00Z", ct);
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

    private const System.Text.Json.JsonValueKind JsonNull = System.Text.Json.JsonValueKind.Null;

    private static object Body(Guid zoneId, string validFrom, string? validTo) => new
    {
        zoneId,
        validFrom,
        validTo,
        pricePerHour = 2.00m,
        minimumPerPeriod = 1.00m,
        maximumPerPeriod = 15.00m,
    };

    private static async Task<Guid> CreateAsync(HttpClient client, Guid zoneId, string validFrom, string? validTo, CancellationToken ct)
    {
        using var response = await client.PostAsJsonAsync("/api/v1/tariffs", Body(zoneId, validFrom, validTo), ct);
        return (await OperatorApi.CreatedAsync(response, ct)).GetProperty("id").GetGuid();
    }
}
