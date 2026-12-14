using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Api.Configuration;

/// <summary>RF-06, parks: GET, POST and PUT /api/v1/parks for the ParkOperator role.</summary>
[Trait("Category", "Integration")]
public abstract class ParkEndpointsScenarios(ApiFactory factory)
{
    private readonly ITestDatabase postgres = factory.Database;

    [Fact]
    public async Task Create_ValidPark_Returns201AndWritesAuditAndOutbox()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = OperatorApi.Client(factory);
        var request = OperatorApi.ParkBody(name: "Baixa", capacity: 120);

        using var response = await client.PostAsJsonAsync("/api/v1/parks", request, ct);

        var park = await OperatorApi.CreatedAsync(response, ct);
        var id = park.GetProperty("id").GetGuid();
        Assert.Equal(7, id.Version);
        Assert.Equal("Baixa", park.GetProperty("name").GetString());
        Assert.Equal(120, park.GetProperty("capacity").GetInt32());
        Assert.Equal("Garage", park.GetProperty("type").GetString());
        Assert.Equal(38.7107, park.GetProperty("latitude").GetDouble());
        Assert.Equal(1, park.GetProperty("version").GetInt64());
        Assert.Equal(["created:Park:true"], await OperatorApi.AuditActionsAsync(postgres, id, ct));
        if (!factory.PublishesDomainEvents)
        {
            Assert.Equal(0, await OperatorApi.OutboxRowsAsync(postgres, ct));
            return;
        }

        var (type, payload) = Assert.Single(await OperatorApi.OutboxForAsync(postgres, "parkId", id, ct));
        Assert.Equal("parks.changed", type);
        Assert.Equal(120, payload.GetProperty("capacity").GetInt32());
        Assert.Equal("Garage", payload.GetProperty("parkType").GetString());
        Assert.Equal(1, payload.GetProperty("version").GetInt64());
    }

    [Theory]
    [InlineData("", 10, 38.7)]           // blank name
    [InlineData("Baixa", 0, 38.7)]       // capacity must be positive (spec section 5)
    [InlineData("Baixa", 10, 91.0)]      // latitude out of range
    [InlineData("Baixa", 10, 86.0)]      // beyond what the availability geography holds (F4-LAT)
    [InlineData("Baixa", 10, -85.06)]
    public async Task Create_InvalidBody_Returns400ValidationFailed(string name, int capacity, double latitude)
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = OperatorApi.Client(factory);

        using var response = await client.PostAsJsonAsync("/api/v1/parks", OperatorApi.ParkBody(name, capacity, latitude), ct);

        var problem = await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.BadRequest, "validation-failed", ct);
        Assert.Equal(JsonValueKind.Object, problem.GetProperty("errors").ValueKind);
    }

    [Fact]
    public async Task Create_NameWithNul_Returns400ValidationFailed()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = OperatorApi.Client(factory);

        using var response = await client.PostAsJsonAsync("/api/v1/parks", OperatorApi.ParkBody(name: "Bai\0xa"), ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.BadRequest, "validation-failed", ct);
    }

    /// <summary>The order of the relational variants' collation: case and hyphens do not come first.</summary>
    [Fact]
    public async Task List_OrdersByNameAlikeInTheThreeVariants()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = OperatorApi.Client(factory);
        // The database is shared by the tests of this class: these names are picked out by their prefix.
        var prefix = $"order{Guid.CreateVersion7():N} ";
        foreach (var name in new[] { "B1", "A-2", "a1", "b-1", "A-10", "A1" })
        {
            using var created = await client.PostAsJsonAsync("/api/v1/parks", OperatorApi.ParkBody(name: prefix + name), ct);
            await OperatorApi.CreatedAsync(created, ct);
        }

        using var response = await client.GetAsync("/api/v1/parks", ct);

        var parks = await OperatorApi.OkAsync(response, ct);
        Assert.Equal(
            ["a1", "A1", "A-10", "A-2", "b-1", "B1"],
            parks.EnumerateArray()
                .Select(park => park.GetProperty("name").GetString()!)
                .Where(name => name.StartsWith(prefix, StringComparison.Ordinal))
                .Select(name => name[prefix.Length..]));
    }

    [Theory]
    [InlineData(85.05112878)]
    [InlineData(-85.05112878)]
    public async Task Create_LatitudeAtTheLimit_Returns201(double latitude)
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = OperatorApi.Client(factory);

        using var response = await client.PostAsJsonAsync("/api/v1/parks", OperatorApi.ParkBody(latitude: latitude), ct);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task Create_UnknownParkType_Returns400ValidationFailed()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = OperatorApi.Client(factory);
        var body = new { name = "Baixa", latitude = 38.7, longitude = -9.1, capacity = 10, type = "Helipad", operatorId = Guid.CreateVersion7(), zoneId = Guid.CreateVersion7() };

        using var response = await client.PostAsJsonAsync("/api/v1/parks", body, ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.BadRequest, "validation-failed", ct);
    }

    [Theory]
    [InlineData("Driver")]
    [InlineData("MunicipalManager")]
    public async Task Create_WithoutParkOperatorRole_Returns403(string role)
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = OperatorApi.Client(factory, role);

        using var response = await client.PostAsJsonAsync("/api/v1/parks", OperatorApi.ParkBody(), ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.Forbidden, "forbidden", ct);
    }

    [Fact]
    public async Task Get_ExistingPark_Returns200()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = OperatorApi.Client(factory);
        var id = await OperatorApi.CreateParkAsync(client, ct);

        using var response = await client.GetAsync($"/api/v1/parks/{id}", ct);

        var park = await OperatorApi.OkAsync(response, ct);
        Assert.Equal(id, park.GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task Get_UnknownPark_Returns404()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = OperatorApi.Client(factory);

        using var response = await client.GetAsync($"/api/v1/parks/{Guid.CreateVersion7()}", ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.NotFound, "not-found", ct);
    }

    [Fact]
    public async Task List_AfterCreate_ContainsPark()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = OperatorApi.Client(factory);
        var id = await OperatorApi.CreateParkAsync(client, ct);

        using var response = await client.GetAsync("/api/v1/parks", ct);

        var parks = await OperatorApi.OkAsync(response, ct);
        Assert.Contains(parks.EnumerateArray(), park => park.GetProperty("id").GetGuid() == id);
    }

    [Fact]
    public async Task Update_ExistingPark_Returns200WithNextVersionAndWritesOutbox()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = OperatorApi.Client(factory);
        var id = await OperatorApi.CreateParkAsync(client, ct);

        using var response = await client.PutAsJsonAsync($"/api/v1/parks/{id}", OperatorApi.ParkBody(name: "Baixa Norte", capacity: 150), ct);

        var park = await OperatorApi.OkAsync(response, ct);
        Assert.Equal("Baixa Norte", park.GetProperty("name").GetString());
        Assert.Equal(2, park.GetProperty("version").GetInt64());
        Assert.Equal(["created:Park:true", "updated:Park:true"], await OperatorApi.AuditActionsAsync(postgres, id, ct));
        if (!factory.PublishesDomainEvents)
        {
            Assert.Equal(0, await OperatorApi.OutboxRowsAsync(postgres, ct));
            return;
        }

        var messages = await OperatorApi.OutboxForAsync(postgres, "parkId", id, ct);
        Assert.Equal([1L, 2L], messages.Select(message => message.Payload.GetProperty("version").GetInt64()));
    }

    [Fact]
    public async Task Update_LatitudeBeyondTheGeography_Returns400ValidationFailed()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = OperatorApi.Client(factory);
        var id = await OperatorApi.CreateParkAsync(client, ct);

        using var response = await client.PutAsJsonAsync($"/api/v1/parks/{id}", OperatorApi.ParkBody(latitude: 86), ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.BadRequest, "validation-failed", ct);
    }

    [Fact]
    public async Task Update_UnknownPark_Returns404()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = OperatorApi.Client(factory);

        using var response = await client.PutAsJsonAsync($"/api/v1/parks/{Guid.CreateVersion7()}", OperatorApi.ParkBody(), ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.NotFound, "not-found", ct);
    }
}
