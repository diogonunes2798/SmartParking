using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Api.Reports;

/// <summary>
/// RF-05 (spec section 8; F4-REPORT): occupancy and revenue reports read only the summary tables,
/// over [from, to) in UTC aligned to the granularity, grouped by one dimension, as JSON or CSV. The
/// summaries are seeded here directly (their computation is D1); each test uses its own year, and no
/// other test writes the assembly database's analytics tables.
/// </summary>
[Trait("Category", "Integration")]
public abstract class ReportEndpointsScenarios(ApiFactory factory)
{
    private readonly ITestDatabase postgres = factory.Database;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Occupancy_GroupedByZone_SumsSecondsAndDividesTheSums()
    {
        var zone = Guid.CreateVersion7();
        var park = Guid.CreateVersion7();
        var start = Utc(2031, 1, 6, 10);
        // Different available seconds, so the ratio of the sums (0.5) differs from the mean of the rates (0.625).
        await OccupancyAsync("hour", start, Guid.CreateVersion7(), park, zone, "Car", 900, 3600, 2);
        await OccupancyAsync("hour", start, Guid.CreateVersion7(), park, zone, "Van", 1800, 1800, 1);
        await OccupancyAsync("hour", start.AddHours(1), Guid.CreateVersion7(), park, zone, "Car", 0, 3600, 0);
        await OccupancyAsync("hour", start.AddHours(2), Guid.CreateVersion7(), park, zone, "Car", 3600, 3600, 0);
        await ExecuteAsync(
            """
            INSERT INTO analytics.aggregation_state (id, aggregated_from, aggregated_until, received_watermark) VALUES (1, $1, $2, $2)
            ON CONFLICT (id) DO UPDATE SET aggregated_from = $1, aggregated_until = $2, received_watermark = $2
            """,
            start.UtcDateTime, start.AddHours(3).UtcDateTime);

        // [10:00, 12:00): the 12:00 row is excluded.
        var body = await GetOkAsync("occupancy?from=2031-01-06T10:00:00Z&to=2031-01-06T12:00:00Z&granularity=hour&groupBy=zone");

        Assert.Equal("hour", body.GetProperty("granularity").GetString());
        Assert.Equal("zone", body.GetProperty("groupBy").GetString());
        Assert.Equal(start.AddHours(3), body.GetProperty("computedUntil").GetDateTimeOffset());
        var rows = body.GetProperty("rows").EnumerateArray().ToList();
        Assert.Equal(2, rows.Count);
        Assert.Equal(start, rows[0].GetProperty("periodStart").GetDateTimeOffset());
        Assert.Equal(zone.ToString(), rows[0].GetProperty("key").GetString());
        Assert.Equal(2700m, rows[0].GetProperty("occupiedSeconds").GetDecimal());
        Assert.Equal(5400m, rows[0].GetProperty("availableSeconds").GetDecimal());
        Assert.Equal(0.5m, rows[0].GetProperty("rate").GetDecimal());
        Assert.Equal(3, rows[0].GetProperty("transitions").GetInt64());
        Assert.Equal(start.AddHours(1), rows[1].GetProperty("periodStart").GetDateTimeOffset());
        Assert.Equal(0m, rows[1].GetProperty("rate").GetDecimal());
    }

    [Fact]
    public async Task Occupancy_ByVehicleTypePerDayAndByParkAndSlot_UsesThatDimension()
    {
        var (slot, park, zone) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        var day = Utc(2032, 3, 1, 0);
        await OccupancyAsync("day", day, slot, park, zone, "Car", 100, 200, 4);
        await OccupancyAsync("day", day, Guid.CreateVersion7(), park, zone, "Van", 50, 200, 1);
        const string range = "from=2032-03-01T00:00:00Z&to=2032-03-02T00:00:00Z&granularity=day";

        var byType = (await GetOkAsync($"occupancy?{range}&groupBy=vehicleType")).GetProperty("rows");
        var byPark = (await GetOkAsync($"occupancy?{range}&groupBy=park")).GetProperty("rows");
        var bySlot = (await GetOkAsync($"occupancy?{range}&groupBy=slot")).GetProperty("rows");

        Assert.Equal(["Car", "Van"], byType.EnumerateArray().Select(row => row.GetProperty("key").GetString()));
        Assert.Equal(park.ToString(), Assert.Single(byPark.EnumerateArray()).GetProperty("key").GetString());
        Assert.Equal(150m, byPark[0].GetProperty("occupiedSeconds").GetDecimal());
        Assert.Equal(2, bySlot.GetArrayLength());
    }

    [Fact]
    public async Task Revenue_GroupedByParkPerMonth_SumsAmountsAndPayments()
    {
        var (park, zone) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        var month = Utc(2033, 4, 1, 0);
        await RevenueAsync("month", month, Guid.CreateVersion7(), park, zone, "Car", 10.50m, 2);
        await RevenueAsync("month", month, Guid.CreateVersion7(), park, zone, "Van", 4.25m, 1);

        var body = await GetOkAsync("revenue?from=2033-04-01T00:00:00Z&to=2033-05-01T00:00:00Z&granularity=month&groupBy=park");

        var row = Assert.Single(body.GetProperty("rows").EnumerateArray());
        Assert.Equal(park.ToString(), row.GetProperty("key").GetString());
        Assert.Equal(14.75m, row.GetProperty("amount").GetDecimal());
        Assert.Equal(3, row.GetProperty("payments").GetInt64());
        Assert.False(body.TryGetProperty("computedUntil", out _));
    }

    [Fact]
    public async Task Report_FormatCsv_ReturnsAnInvariantCsvAttachment()
    {
        var (park, zone) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        var week = Utc(2034, 1, 2, 0);   // a Monday
        await OccupancyAsync("week", week, Guid.CreateVersion7(), park, zone, "Car", 1234.5m, 3600, 7);
        await RevenueAsync("week", week, Guid.CreateVersion7(), park, zone, "Car", 1234.50m, 2);
        const string range = "from=2034-01-02T00:00:00Z&to=2034-01-09T00:00:00Z&granularity=week&groupBy=park&format=csv";

        using var client = Manager();
        using var occupancy = await client.GetAsync($"/api/v1/reports/occupancy?{range}", Ct);
        using var revenue = await client.GetAsync($"/api/v1/reports/revenue?{range}", Ct);

        Assert.Equal(HttpStatusCode.OK, occupancy.StatusCode);
        Assert.Equal("text/csv", occupancy.Content.Headers.ContentType?.MediaType);
        Assert.Equal("utf-8", occupancy.Content.Headers.ContentType?.CharSet);
        Assert.Equal("occupancy.csv", occupancy.Content.Headers.ContentDisposition?.FileName);
        Assert.Equal(
            "periodStart,key,occupiedSeconds,availableSeconds,rate,transitions\r\n"
            + $"2034-01-02T00:00:00Z,{park},1234.500,3600.000,0.342917,7\r\n",
            await occupancy.Content.ReadAsStringAsync(Ct));
        Assert.Equal("revenue.csv", revenue.Content.Headers.ContentDisposition?.FileName);
        Assert.Equal(
            $"periodStart,key,amount,payments\r\n2034-01-02T00:00:00Z,{park},1234.50,2\r\n",
            await revenue.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task Report_RangeWithoutData_ReturnsNoRows()
    {
        var body = await GetOkAsync("revenue?from=2040-01-01T00:00:00Z&to=2040-01-02T00:00:00Z&granularity=day&groupBy=zone&format=json");

        Assert.Equal(0, body.GetProperty("rows").GetArrayLength());
    }

    [Theory]
    [InlineData("to=2031-01-02T00:00:00Z&granularity=day&groupBy=park", "from")]
    [InlineData("from=2031-01-01T00:00:00Z&granularity=day&groupBy=park", "to")]
    [InlineData("from=2031-01-01T00:00:00&to=2031-01-02T00:00:00Z&granularity=day&groupBy=park", "from")]
    [InlineData("from=2031-01-01T00:00:00%2B01:00&to=2031-01-02T00:00:00Z&granularity=day&groupBy=park", "from")]
    [InlineData("from=2031-01-01T00:30:00Z&to=2031-01-02T00:00:00Z&granularity=hour&groupBy=park", "from")]
    [InlineData("from=2031-01-01T00:00:00Z&to=2031-01-02T01:00:00Z&granularity=day&groupBy=park", "to")]
    [InlineData("from=2031-01-07T00:00:00Z&to=2031-01-13T00:00:00Z&granularity=week&groupBy=park", "from")]
    [InlineData("from=2031-01-02T00:00:00Z&to=2031-03-01T00:00:00Z&granularity=month&groupBy=park", "from")]
    [InlineData("from=2031-01-02T00:00:00Z&to=2031-01-02T00:00:00Z&granularity=day&groupBy=park", "to")]
    [InlineData("from=2031-01-01T00:00:00Z&to=2031-01-02T00:00:00Z&groupBy=park", "granularity")]
    [InlineData("from=2031-01-01T00:00:00Z&to=2031-01-02T00:00:00Z&granularity=minute&groupBy=park", "granularity")]
    [InlineData("from=2031-01-01T00:00:00Z&to=2031-01-02T00:00:00Z&granularity=1&groupBy=park", "granularity")]
    [InlineData("from=2031-01-01T00:00:00Z&to=2031-01-02T00:00:00Z&granularity=day", "groupBy")]
    [InlineData("from=2031-01-01T00:00:00Z&to=2031-01-02T00:00:00Z&granularity=day&groupBy=operator", "groupBy")]
    [InlineData("from=2031-01-01T00:00:00Z&to=2031-01-02T00:00:00Z&granularity=day&groupBy=park&format=xml", "format")]
    public async Task Report_InvalidQuery_Returns400WithTheField(string query, string field)
    {
        using var client = Manager();

        foreach (var report in new[] { "occupancy", "revenue" })
        {
            using var response = await client.GetAsync($"/api/v1/reports/{report}?{query}", Ct);

            var problem = await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.BadRequest, "validation-failed", Ct);
            Assert.True(problem.GetProperty("errors").TryGetProperty(field, out _), $"{report}: no error for {field}");
        }
    }

    [Fact]
    public async Task Report_MoreRowsThanTheLimit_Returns400()
    {
        var (park, zone) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        var day = Utc(2035, 5, 1, 0);
        await RevenueAsync("day", day, Guid.CreateVersion7(), park, zone, "Car", 1.00m, 1);
        await RevenueAsync("day", day, Guid.CreateVersion7(), park, zone, "Van", 1.00m, 1);
        await using var limited = factory.WithWebHostBuilder(builder => builder.UseSetting("Reports:MaxRows", "1"));
        using var client = limited.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", factory.Tokens.Create(["MunicipalManager"]));
        const string range = "from=2035-05-01T00:00:00Z&to=2035-05-02T00:00:00Z&granularity=day";

        using var tooMany = await client.GetAsync($"/api/v1/reports/revenue?{range}&groupBy=slot", Ct);
        using var within = await client.GetAsync($"/api/v1/reports/revenue?{range}&groupBy=park", Ct);

        await ProblemAssertions.AssertProblemAsync(tooMany, HttpStatusCode.BadRequest, "validation-failed", Ct);
        Assert.Equal(HttpStatusCode.OK, within.StatusCode);
    }

    [Theory]
    [InlineData("Driver")]
    [InlineData("ParkOperator")]
    [InlineData("Admin")]
    [InlineData("Sensor")]
    public async Task Report_OtherRole_Returns403(string role)
    {
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", factory.Tokens.Create([role]));

        using var response = await client.GetAsync(
            "/api/v1/reports/occupancy?from=2031-01-01T00:00:00Z&to=2031-01-02T00:00:00Z&granularity=day&groupBy=park", Ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Report_WithoutToken_Returns401()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(
            "/api/v1/reports/revenue?from=2031-01-01T00:00:00Z&to=2031-01-02T00:00:00Z&granularity=day&groupBy=park", Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private static DateTimeOffset Utc(int year, int month, int day, int hour) => new(year, month, day, hour, 0, 0, TimeSpan.Zero);

    private HttpClient Manager()
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", factory.Tokens.Create(["MunicipalManager"]));
        return client;
    }

    private async Task<JsonElement> GetOkAsync(string report)
    {
        using var client = Manager();
        using var response = await client.GetAsync($"/api/v1/reports/{report}", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private Task OccupancyAsync(
        string level, DateTimeOffset period, Guid slot, Guid park, Guid zone, string vehicleType, decimal occupied, decimal available, int transitions) =>
        ExecuteAsync(
            $"INSERT INTO analytics.occupancy_{level} (period_start, slot_id, park_id, zone_id, vehicle_type, occupied_seconds, available_seconds, transitions) VALUES ($1, $2, $3, $4, $5, $6, $7, $8)",
            period.UtcDateTime, slot, park, zone, vehicleType, occupied, available, transitions);

    private Task RevenueAsync(
        string level, DateTimeOffset period, Guid slot, Guid park, Guid zone, string vehicleType, decimal amount, long payments) =>
        ExecuteAsync(
            $"INSERT INTO analytics.revenue_{level} (period_start, slot_id, park_id, zone_id, vehicle_type, amount, payments) VALUES ($1, $2, $3, $4, $5, $6, $7)",
            period.UtcDateTime, slot, park, zone, vehicleType, amount, payments);

    private async Task ExecuteAsync(string sql, params object[] parameters)
    {
        await using var command = postgres.DataSource.CreateCommand(sql);
        foreach (var parameter in parameters)
        {
            command.Parameters.AddWithValue(parameter);
        }

        await command.ExecuteNonQueryAsync(Ct);
    }
}
